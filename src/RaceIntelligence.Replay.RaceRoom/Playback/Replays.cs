using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>Every replay that is playing, and for a while those that have ended.</summary>
internal sealed partial class Replays(
    IServiceScopeFactory scopes,
    IOptions<ReplayOptions> options,
    TimeProvider clock,
    ILoggerFactory loggers) : IHostedService, IDisposable
{
    /// <summary>About half a minute of driving.</summary>
    private const int SamplesPerPage = 2000;

    /// <summary>Two minutes.</summary>
    private const int SnapshotsPerPage = 240;

    /// <summary>
    /// A session without an end can still go on if its data is newer than this. An older one was broken off.
    /// Longer than a collector waits for a paused game.
    /// </summary>
    private static readonly TimeSpan StillDriven = TimeSpan.FromMinutes(15);

    /// <summary>How long a page can still ask how a replay ended.</summary>
    private static readonly TimeSpan Remembered = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<Guid, RunningReplay> _replays = new();
    private readonly SemaphoreSlim _starting = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private readonly ILogger _logger = loggers.CreateLogger<Replays>();
    private readonly ReplayOptions _options = options.Value;

    /// <summary>Without a key the hub would not let a replay in.</summary>
    public bool Enabled => !string.IsNullOrWhiteSpace(_options.Key);

    /// <summary>Starts playing a session, or finds the replay of it that is already playing.</summary>
    public async Task<StartReplayResult> PlayAsync(Guid id, CancellationToken ct)
    {
        await _starting.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Forget();
            using var scope = scopes.CreateScope();
            if (await scope.ServiceProvider.GetRequiredService<ISessionReader>().FindAsync(id, ct).ConfigureAwait(false) is not { } session)
            {
                return new SessionMissing();
            }

            var playing = _replays.Values.Where(replay => replay.IsPlaying).ToList();
            if (playing.Find(replay => replay.SessionId == session.SessionId && replay.Recordings == session.Recordings.Count) is { } same)
            {
                same.Watched();
                return same;
            }

            if (playing.Count >= _options.MaxPlaying)
            {
                return new TooManyReplays(_options.MaxPlaying);
            }

            var recorded = await ReadAsync(scope.ServiceProvider, session, ct).ConfigureAwait(false);
            if (recorded.Count == 0)
            {
                return new NothingRecorded();
            }

            // The timing can begin before the telemetry, and go on after it.
            var timing = await scope.ServiceProvider.GetRequiredService<IPlaybackReader>()
                .FindTimingSpanAsync(session.SessionId, ct).ConfigureAwait(false);
            var first = recorded.Select(one => (DateTimeOffset?)one.First).Append(timing?.First).Min()!.Value;
            var last = recorded.Select(one => (DateTimeOffset?)one.Last).Append(timing?.Last).Max()!.Value;
            if (session.Recordings.Any(recording => recording.EndedAtUtc is null) && clock.GetUtcNow() - last < StillDriven)
            {
                return new NotFinished();
            }

            var cars = await scope.ServiceProvider.GetRequiredService<ITimingReader>()
                .ListCarsAsync(session.SessionId, ct).ConfigureAwait(false);
            var played = new RecordedSession(session, cars, recorded, Samples, Timing(session.SessionId));
            var replay = new RunningReplay(session.SessionId, session.Recordings.Count, played.Drivers, new Playhead(first, clock), first, last, clock);
            _replays[replay.Id] = replay;
            replay.Running = Task.Run(
                () => RunAsync(replay, played),
                CancellationToken.None);
            return replay;
        }
        finally
        {
            _starting.Release();
        }
    }

    public RunningReplay? Find(Guid id) => _replays.GetValueOrDefault(id);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            LogOff();
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(_replays.Values.Select(replay => replay.Running))
            .WaitAsync(cancellationToken)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    public void Dispose()
    {
        _stopping.Dispose();
        _starting.Dispose();
    }

    private void Forget()
    {
        foreach (var replay in _replays.Values.Where(replay => !replay.IsPlaying && replay.EndedAt + Remembered < clock.GetUtcNow()))
        {
            _replays.TryRemove(replay.Id, out _);
        }
    }

    /// <summary>Every recording of a session that has telemetry.</summary>
    private static async Task<IReadOnlyList<StoredTelemetry>> ReadAsync(IServiceProvider services, StoredSession session, CancellationToken ct)
    {
        var recordings = services.GetRequiredService<IRecordingReader>();
        var playback = services.GetRequiredService<IPlaybackReader>();
        var recorded = new List<StoredTelemetry>();
        foreach (var recording in session.Recordings)
        {
            if (await playback.FindSpanAsync(recording.RecordingId, ct).ConfigureAwait(false) is not var (first, last))
            {
                continue;
            }

            recorded.Add(new StoredTelemetry
            {
                Recording = recording,
                Laps = await recordings.ListLapsAsync(recording.RecordingId, ct).ConfigureAwait(false),
                Windows = await playback.ListOperatingWindowsAsync(recording.RecordingId, ct).ConfigureAwait(false),
                First = first - recording.ClockAhead,
                Last = last - recording.ClockAhead,
            });
        }

        return recorded;
    }

    private async Task RunAsync(RunningReplay replay, RecordedSession session)
    {
        var ct = _stopping.Token;
        var outboxes = session.Recordings.ToDictionary(recording => recording, _ => new LiveOutbox(loggers.CreateLogger<LiveOutbox>()));
        var publishers = outboxes.Values.Select(outbox => Publisher(replay.Id, outbox)).ToList();

        LogStarted(replay.Id, replay.SessionId, session.Recordings.Count);
        var failed = false;
        try
        {
            foreach (var publisher in publishers)
            {
                await publisher.StartAsync(ct).ConfigureAwait(false);
            }

            await new Player(session, replay.Playhead, recording => outboxes[recording], Options.Create(new LiveOptions()), clock)
                .RunAsync(() => clock.GetUtcNow() - replay.LastWatched < _options.StopsAfter, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The service is stopping.
        }
        catch (Exception ex)
        {
            failed = true;
            LogFailed(ex, replay.Id);
        }
        finally
        {
            replay.End(failed);
            await Task.WhenAll(publishers.Select(publisher => publisher.StopAsync(CancellationToken.None))).ConfigureAwait(false);
            publishers.ForEach(publisher => publisher.Dispose());
            LogEnded(replay.Id);
        }
    }

    /// <summary>One connection to the hub, which makes it one driver there.</summary>
    private LivePublishService Publisher(Guid replayId, LiveOutbox outbox)
    {
        var live = Options.Create(new LiveOptions
        {
            Enabled = true,
            BaseUrl = _options.HubUrl,
            ApiKey = _options.Key!,
            ClientId = Guid.NewGuid(),
            ClientName = "Replay",
        });
        var connections = new LiveWebSocketConnectionFactory(live, loggers.CreateLogger<LiveWebSocketConnectionFactory>())
        {
            GameKey = RaceRoomGame.Identity.Key,
            Capabilities = (ulong)RaceRoomGame.Capabilities,
            ReplayId = replayId,
        };
        return new LivePublishService(outbox, connections, live, clock, loggers.CreateLogger<LivePublishService>());
    }

    private AheadReader<RaceRoomTelemetrySample> Samples(StoredRecording recording) => new(
        async (after, ct) =>
        {
            using var scope = scopes.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IPlaybackReader>()
                .ReadSamplesAsync(recording.RecordingId, after, SamplesPerPage, ct).ConfigureAwait(false);
        },
        sample => sample.Timestamp);

    /// <summary>
    /// There is no more of it when the session becomes part of another one meanwhile, where the cars have other
    /// numbers. The replay then goes on with the cars of those who recorded.
    /// </summary>
    private AheadReader<TimingSnapshot> Timing(Guid sessionId) => new(
        async (after, ct) =>
        {
            using var scope = scopes.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ITimingReader>()
                .ReadAsync(sessionId, after?.CapturedAtUtc, SnapshotsPerPage, ct).ConfigureAwait(false);
        },
        snapshot => snapshot.CapturedAtUtc);

    [LoggerMessage(LogLevel.Information, "Replays are off, because Replay:Key is not set.")]
    private partial void LogOff();

    [LoggerMessage(LogLevel.Information, "Replay {ReplayId} of session {SessionId} started, with {Recordings} recordings.")]
    private partial void LogStarted(Guid replayId, Guid sessionId, int recordings);

    [LoggerMessage(LogLevel.Information, "Replay {ReplayId} ended.")]
    private partial void LogEnded(Guid replayId);

    [LoggerMessage(LogLevel.Error, "Replay {ReplayId} failed.")]
    private partial void LogFailed(Exception exception, Guid replayId);
}

internal sealed record SessionMissing;

/// <summary>The session has no telemetry, so there is nothing to play.</summary>
internal sealed record NothingRecorded;

/// <summary>The session is still being driven, so what is stored of it changes all the time.</summary>
internal sealed record NotFinished;

internal sealed record TooManyReplays(int Max);

internal union StartReplayResult(RunningReplay, SessionMissing, NothingRecorded, NotFinished, TooManyReplays);
