using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.RaceRoom;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>
/// Plays a session into the same observers that collectors fill from the game, one for each recording, so that
/// the hub and the dashboard cannot tell the difference.
/// </summary>
internal sealed class Player
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(16);

    /// <summary>
    /// How often the timing is sent again during a pause. Often enough that nobody takes the silence for a
    /// lost connection.
    /// </summary>
    private static readonly TimeSpan PausedInterval = TimeSpan.FromSeconds(1);

    /// <summary>Longer without any recording is skipped, such as when the game was paused.</summary>
    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(2);

    /// <summary>What was sent last has to be on its way before the end is announced, which empties the outbox.</summary>
    private static readonly TimeSpan LastWords = TimeSpan.FromMilliseconds(300);

    private readonly RecordedSession _session;
    private readonly Playhead _playhead;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _standingsInterval;
    private readonly IReadOnlyList<Sender> _senders;
    private DateTimeOffset _nextStandings;
    private bool _wasPaused;
    private (double Seconds, DateTimeOffset At)? _gameTime;

    /// <summary>What one collector would have sent.</summary>
    private sealed record Sender(Recording Recording, LiveObserver<RaceRoomReading> Observer)
    {
        /// <summary>Whether the driver is in the session, as far as the hub knows.</summary>
        public bool Present { get; set; }
    }

    /// <param name="session">What is played.</param>
    /// <param name="playhead">Where it is.</param>
    /// <param name="outboxOf">Where what a recording says goes to. One for each, as the hub tells drivers apart by connection.</param>
    /// <param name="options">How often something is sent.</param>
    /// <param name="clock">Real time.</param>
    public Player(
        RecordedSession session, Playhead playhead, Func<Recording, ILiveOutbox> outboxOf, IOptions<LiveOptions> options, TimeProvider clock)
    {
        _session = session;
        _playhead = playhead;
        _clock = clock;
        _standingsInterval = options.Value.StandingsInterval;
        _senders =
        [
            .. session.Recordings.Select(recording => new Sender(
                recording,
                new LiveObserver<RaceRoomReading>(outboxOf(recording), new RaceRoomLiveProjection(), options, clock))),
        ];
    }

    /// <summary>Returns at the end of the session, or as soon as <paramref name="goOn"/> says no.</summary>
    public async Task RunAsync(Func<bool> goOn, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Tick, _clock);
        while (goOn() && await StepAsync(ct).ConfigureAwait(false))
        {
            await timer.WaitForNextTickAsync(ct).ConfigureAwait(false);
        }

        await Task.Delay(LastWords, _clock, ct).ConfigureAwait(false);
        foreach (var sender in _senders.Where(sender => sender.Present))
        {
            await LeaveAsync(sender, ct).ConfigureAwait(false);
        }

        await Task.Delay(LastWords, _clock, ct).ConfigureAwait(false);
    }

    /// <summary>Sends what has come due since the last step.</summary>
    /// <returns>Whether there is more to play.</returns>
    internal async ValueTask<bool> StepAsync(CancellationToken ct)
    {
        _playhead.Advance();
        await _session.MoveToAsync(_playhead.Position, ct).ConfigureAwait(false);
        if (_session.NextTime is { } next && next - _playhead.Position > LongestSilence)
        {
            _playhead.SkipTo(next);
            await _session.MoveToAsync(_playhead.Position, ct).ConfigureAwait(false);
        }

        var position = _playhead.Position;
        await ComeAndGoAsync(position, ct).ConfigureAwait(false);
        var sessionClock = _session.ClockAt(position);
        foreach (var sender in _senders.Where(sender => sender.Present))
        {
            if (sender.Recording.TakeReading(sessionClock) is { } reading)
            {
                sender.Observer.OnSample(reading, ct);
            }
        }

        var now = _clock.GetUtcNow();
        var paused = _playhead.Paused;
        var ended = _session.NextTime is null;
        if (now >= _nextStandings || ended || _wasPaused != paused)
        {
            _nextStandings = now + (paused ? PausedInterval : _standingsInterval);
            SendStandings(position, ct);
        }

        _wasPaused = paused;
        return !ended;
    }

    /// <summary>
    /// Drivers are in the session for as long as they were recording. There is always somebody, because the
    /// timing can begin before the first of them and go on after the last.
    /// </summary>
    private async ValueTask ComeAndGoAsync(DateTimeOffset position, CancellationToken ct)
    {
        var recording = _senders.Where(sender => sender.Recording.Lasts(position)).ToList();
        if (recording.Count == 0)
        {
            if (_senders.Any(sender => sender.Present))
            {
                return;
            }

            recording = [_senders.MinBy(sender => sender.Recording.First)!];
        }

        foreach (var sender in recording.Where(sender => !sender.Present))
        {
            sender.Present = true;
            await sender.Observer.OnSessionStartedAsync(sender.Recording.Session, ct).ConfigureAwait(false);
        }

        foreach (var sender in _senders.Where(sender => sender.Present).Except(recording).ToList())
        {
            await LeaveAsync(sender, ct).ConfigureAwait(false);
        }
    }

    private async ValueTask LeaveAsync(Sender sender, CancellationToken ct)
    {
        sender.Present = false;
        await sender.Observer.OnSessionEndedAsync(sender.Recording.Session.RecordingId, _clock.GetUtcNow(), ct).ConfigureAwait(false);
    }

    /// <summary>Everybody sends the same, so that the timing goes on when one of them leaves.</summary>
    private void SendStandings(DateTimeOffset position, CancellationToken ct)
    {
        var present = _senders.Where(sender => sender.Present).ToList();
        if (_session.StandingsAt(position, [.. present.Select(sender => sender.Recording)]) is not { } standings)
        {
            return;
        }

        // The hub would use its own clock for timing without a game time, and that one neither pauses nor
        // goes faster.
        var seconds = standings.SimulationTime
            ?? (_gameTime is { } last ? last.Seconds + (position - last.At).TotalSeconds : 0);
        _gameTime = (seconds, position);
        foreach (var sender in present)
        {
            sender.Observer.OnStandings(
                standings with { RecordingId = sender.Recording.Session.RecordingId, SimulationTime = seconds }, ct);
        }
    }
}
