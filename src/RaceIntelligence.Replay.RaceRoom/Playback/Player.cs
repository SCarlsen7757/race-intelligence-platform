using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.RaceRoom;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>
/// Plays a recording into the same observer that a collector fills from the game, so that the hub and the
/// dashboard cannot tell the difference.
/// </summary>
internal sealed class Player(
    Recording recording,
    Playhead playhead,
    ILiveOutbox outbox,
    IOptions<LiveOptions> options,
    TimeProvider clock)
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

    private readonly LiveObserver<RaceRoomReading> _observer = new(outbox, new RaceRoomLiveProjection(), options, clock);
    private DateTimeOffset _nextStandings;
    private bool _wasPaused;
    private (double Seconds, DateTimeOffset At)? _gameTime;

    /// <summary>Returns at the end of the recording, or as soon as <paramref name="goOn"/> says no.</summary>
    public async Task RunAsync(Func<bool> goOn, CancellationToken ct)
    {
        await _observer.OnSessionStartedAsync(recording.Session, ct).ConfigureAwait(false);
        using var timer = new PeriodicTimer(Tick, clock);
        while (goOn() && await StepAsync(ct).ConfigureAwait(false))
        {
            await timer.WaitForNextTickAsync(ct).ConfigureAwait(false);
        }

        await Task.Delay(LastWords, clock, ct).ConfigureAwait(false);
        await _observer.OnSessionEndedAsync(recording.Session.RecordingId, clock.GetUtcNow(), ct).ConfigureAwait(false);
        await Task.Delay(LastWords, clock, ct).ConfigureAwait(false);
    }

    /// <summary>Sends what has come due since the last step.</summary>
    /// <returns>Whether there is more to play.</returns>
    internal async ValueTask<bool> StepAsync(CancellationToken ct)
    {
        playhead.Advance();
        await recording.MoveToAsync(playhead.Position, ct).ConfigureAwait(false);
        if (recording.NextTime is { } next && next - playhead.Position > LongestSilence)
        {
            playhead.SkipTo(next);
            await recording.MoveToAsync(playhead.Position, ct).ConfigureAwait(false);
        }

        if (recording.TakeReading(playhead.Position) is { } reading)
        {
            _observer.OnSample(reading, ct);
        }

        var now = clock.GetUtcNow();
        var paused = playhead.Paused;
        var ended = recording.NextTime is null;
        if (now >= _nextStandings || ended || _wasPaused != paused)
        {
            _nextStandings = now + (paused ? PausedInterval : _observer.StandingsInterval);
            SendStandings(ct);
        }

        _wasPaused = paused;
        return !ended;
    }

    private void SendStandings(CancellationToken ct)
    {
        if (recording.StandingsAt(playhead.Position) is not { } standings)
        {
            return;
        }

        // The hub would use its own clock for timing without a game time, and that one neither pauses nor
        // goes faster.
        var seconds = standings.SimulationTime
            ?? (_gameTime is { } last ? last.Seconds + (playhead.Position - last.At).TotalSeconds : 0);
        _gameTime = (seconds, playhead.Position);
        _observer.OnStandings(standings with { SimulationTime = seconds }, ct);
    }
}
