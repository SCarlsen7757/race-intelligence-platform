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
    public async Task<StartReplayResult> PlayAsync(Guid recordingId, CancellationToken ct)
    {
        await _starting.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Forget();
            var playing = _replays.Values.Where(replay => replay.IsPlaying).ToList();
            if (playing.Find(replay => replay.RecordingId == recordingId) is { } same)
            {
                same.Watched();
                return same;
            }

            if (playing.Count >= _options.MaxPlaying)
            {
                return new TooManyReplays(_options.MaxPlaying);
            }

            using var scope = scopes.CreateScope();
            var recordings = scope.ServiceProvider.GetRequiredService<IRecordingReader>();
            var playback = scope.ServiceProvider.GetRequiredService<IPlaybackReader>();
            if (await recordings.FindAsync(recordingId, ct).ConfigureAwait(false) is not { } session)
            {
                return new RecordingMissing();
            }

            if (await playback.FindSpanAsync(recordingId, ct).ConfigureAwait(false) is not var (first, last))
            {
                return new NothingRecorded();
            }

            if (session.EndedAtUtc is null && clock.GetUtcNow() - last < StillDriven)
            {
                return new NotFinished();
            }

            var recorded = new RecordedSession
            {
                Session = session,
                Laps = await recordings.ListLapsAsync(recordingId, ct).ConfigureAwait(false),
                Cars = await scope.ServiceProvider.GetRequiredService<ITimingReader>()
                    .ListCarsAsync(session.SessionId, ct).ConfigureAwait(false),
                Windows = await playback.ListOperatingWindowsAsync(recordingId, ct).ConfigureAwait(false),
            };
            var replay = new RunningReplay(recordingId, new Playhead(first, clock), first, last, clock);
            _replays[replay.Id] = replay;
            replay.Running = Task.Run(() => RunAsync(replay, recorded), CancellationToken.None);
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

    private async Task RunAsync(RunningReplay replay, RecordedSession recorded)
    {
        var ct = _stopping.Token;
        var live = Options.Create(new LiveOptions
        {
            Enabled = true,
            BaseUrl = _options.HubUrl,
            ApiKey = _options.Key!,
            ClientId = replay.Id,
            ClientName = "Replay",
        });
        var outbox = new LiveOutbox(loggers.CreateLogger<LiveOutbox>());
        var connections = new LiveWebSocketConnectionFactory(live, loggers.CreateLogger<LiveWebSocketConnectionFactory>())
        {
            GameKey = RaceRoomGame.Identity.Key,
            Capabilities = (ulong)RaceRoomGame.Capabilities,
            ReplayId = replay.Id,
        };
        using var publisher = new LivePublishService(outbox, connections, live, clock, loggers.CreateLogger<LivePublishService>());

        LogStarted(replay.Id, replay.RecordingId);
        var failed = false;
        try
        {
            await publisher.StartAsync(ct).ConfigureAwait(false);
            var recording = new Recording(recorded, Samples(replay.RecordingId), Timing(recorded.Session));
            await new Player(recording, replay.Playhead, outbox, live, clock)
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
            await publisher.StopAsync(CancellationToken.None).ConfigureAwait(false);
            LogEnded(replay.Id);
        }
    }

    private AheadReader<RaceRoomTelemetrySample> Samples(Guid recordingId) => new(
        async (after, ct) =>
        {
            using var scope = scopes.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IPlaybackReader>()
                .ReadSamplesAsync(recordingId, after, SamplesPerPage, ct).ConfigureAwait(false);
        },
        sample => sample.Timestamp);

    /// <summary>In the time of the recording, which is that of its telemetry.</summary>
    private AheadReader<TimingSnapshot> Timing(StoredRecording recording) => new(
        async (after, ct) =>
        {
            using var scope = scopes.CreateScope();
            var snapshots = await scope.ServiceProvider.GetRequiredService<ITimingReader>()
                .ReadAsync(recording.SessionId, after?.CapturedAtUtc - recording.ClockAhead, SnapshotsPerPage, ct).ConfigureAwait(false);
            return [.. snapshots.Select(snapshot => snapshot with { CapturedAtUtc = snapshot.CapturedAtUtc + recording.ClockAhead })];
        },
        snapshot => snapshot.CapturedAtUtc);

    [LoggerMessage(LogLevel.Information, "Replays are off, because Replay:Key is not set.")]
    private partial void LogOff();

    [LoggerMessage(LogLevel.Information, "Replay {ReplayId} of session {RecordingId} started.")]
    private partial void LogStarted(Guid replayId, Guid recordingId);

    [LoggerMessage(LogLevel.Information, "Replay {ReplayId} ended.")]
    private partial void LogEnded(Guid replayId);

    [LoggerMessage(LogLevel.Error, "Replay {ReplayId} failed.")]
    private partial void LogFailed(Exception exception, Guid replayId);
}

internal sealed record RecordingMissing;

/// <summary>The session has no telemetry, so there is nothing to play.</summary>
internal sealed record NothingRecorded;

/// <summary>The session is still being driven, so what is stored of it changes all the time.</summary>
internal sealed record NotFinished;

internal sealed record TooManyReplays(int Max);

internal union StartReplayResult(RunningReplay, RecordingMissing, NothingRecorded, NotFinished, TooManyReplays);
