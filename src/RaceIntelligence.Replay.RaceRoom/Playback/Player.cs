using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Plugins.Live;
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

    /// <summary>The game's time as it was sent last, with what was stored of it and where the replay was then.</summary>
    private (double Sent, double? Stored, DateTimeOffset At)? _gameTime;

    /// <summary>What one collector would have sent.</summary>
    private sealed record Sender(Recording Recording, LiveObserver<RaceRoomReading> Observer)
    {
        /// <summary>Whether the driver is in the session, as far as the hub knows.</summary>
        public bool Present { get; set; }

        /// <summary>In real time, when the last sample was sent. Nobody comes back after that.</summary>
        public DateTimeOffset? DoneAt { get; set; }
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
            Leave(sender);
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
        var joined = Join(position);
        var sessionClock = _session.ClockAt(position);
        foreach (var sender in _senders.Where(sender => sender.Present))
        {
            if (sender.Recording.TakeReading(sessionClock) is { } reading)
            {
                sender.Observer.OnSample(reading);
            }
        }

        var now = _clock.GetUtcNow();
        var paused = _playhead.Paused;
        var ended = _session.NextTime is null;
        // Whoever joined may be the only one a moment later.
        if (now >= _nextStandings || ended || joined || _wasPaused != paused)
        {
            _nextStandings = now + (paused ? PausedInterval : _standingsInterval);
            SendStandings(position);
        }

        _wasPaused = paused;
        Leave(position, now);
        return !ended;
    }

    /// <summary>
    /// Lets those in who have begun to record. The first is there from the beginning, since the timing can
    /// begin before anybody's telemetry.
    /// </summary>
    /// <returns>Whether there was any.</returns>
    private bool Join(DateTimeOffset position)
    {
        var joining = _senders
            .Where(sender => !sender.Present && sender.DoneAt is null && sender.Recording.First <= position)
            .ToList();
        if (joining.Count == 0 && !_senders.Any(sender => sender.Present))
        {
            joining = [_senders.MinBy(sender => sender.Recording.First)!];
        }

        foreach (var sender in joining)
        {
            sender.Present = true;
            sender.Observer.OnSessionStarted(sender.Recording.Session);
        }

        return joining.Count > 0;
    }

    /// <summary>
    /// Lets those go who have stopped recording, once what they sent last is on its way. One stays until
    /// somebody else joins, because the timing can go on after everybody's telemetry.
    /// </summary>
    private void Leave(DateTimeOffset position, DateTimeOffset now)
    {
        foreach (var sender in _senders.Where(sender => sender.Present && sender.Recording.Last <= position))
        {
            sender.DoneAt ??= now;
        }

        var last = _senders.Where(sender => sender.Present).MaxBy(sender => sender.Recording.Last);
        foreach (var sender in _senders.Where(sender => sender.Present && sender != last && sender.DoneAt + LastWords <= now).ToList())
        {
            Leave(sender);
        }
    }

    private void Leave(Sender sender)
    {
        sender.Present = false;
        sender.Observer.OnSessionEnded(sender.Recording.Session.RecordingId, _clock.GetUtcNow());
    }

    /// <summary>Everybody sends the same, so that the timing goes on when one of them leaves.</summary>
    private void SendStandings(DateTimeOffset position)
    {
        var present = _senders.Where(sender => sender.Present).ToList();
        var driving = present.Where(sender => sender.DoneAt is null).Select(sender => sender.Recording);
        if (_session.StandingsAt(position, [.. driving]) is not { } standings)
        {
            return;
        }

        // The hub would use its own clock for timing without a game time, and that one neither pauses nor
        // goes faster. Only what passes is taken from the game, as its time can be there for a part of the session.
        var seconds = standings.SimulationTime ?? 0;
        if (_gameTime is { } last)
        {
            // A silence that was skipped was a pause.
            var passed = standings.SimulationTime - last.Stored
                ?? (position - last.At is { } step && step < LongestSilence ? step.TotalSeconds : 0);
            seconds = last.Sent + Math.Max(0, passed);
        }

        _gameTime = (seconds, standings.SimulationTime, position);
        foreach (var sender in present)
        {
            sender.Observer.OnStandings(
                standings with { RecordingId = sender.Recording.Session.RecordingId, SimulationTime = seconds });
        }
    }
}
