using System.Runtime.CompilerServices;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Stands in for RaceRoom, and reports the simulated race as one of its drivers would see it.</summary>
internal sealed class SimulatedRaceSource(SimulationOptions options, TimeSpan standingsInterval, TimeProvider clock)
    : ITelemetrySource<RaceRoomReading>
{
    private const double SecondsAfterTheFinish = 5;

    // A race that began longer ago than this after its end is over for certain.
    private const double LongestLastLap = 900;

    public GameVersionIdentity? Version => DriverView.Version;

    public SimCapabilities Capabilities => RaceRoomGame.Capabilities;

    public ConnectionState State { get; private set; } = ConnectionState.Connected;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public async IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var start = options.Start?.ToUniversalTime() ?? clock.GetUtcNow();
        var (race, me) = Grid();
        var origin = start;
        // Somebody who joins later has not seen what happened before.
        var over = Due() > race.Seconds + LongestLastLap;
        while (!over && race.Time < Due())
        {
            cancellationToken.ThrowIfCancellationRequested();
            race.Advance();
            me.Advance();
            over = race.Over;
        }

        if (over)
        {
            // Nobody can join it any more, so this drives it once more.
            (race, me) = Grid();
            origin = clock.GetUtcNow();
        }

        State = ConnectionState.InSession;
        me.Join();
        yield return new ConnectionStateChanged { OccurredAtUtc = me.Now, State = State };
        yield return new SessionStarted { OccurredAtUtc = me.Now, Session = me.Session };

        var nextStandings = race.Time;
        double? overAt = null;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16), clock);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            var due = Due();
            while (race.Time < due)
            {
                race.Advance();
                me.Advance();
                var at = me.Now;
                var sampled = false;
                while (me.NextSample() is { } sample)
                {
                    sampled = true;
                    yield return new TelemetrySampleReceived<RaceRoomReading> { OccurredAtUtc = sample.Timestamp, Sample = sample };
                }

                // After the first sample of the new lap, as the connector does it.
                if (sampled && me.NextLap() is { } lap)
                {
                    yield return new LapCompleted { OccurredAtUtc = at, Lap = lap };
                }

                if (race.Time >= nextStandings)
                {
                    nextStandings += standingsInterval > TimeSpan.Zero ? standingsInterval.TotalSeconds : 0.1;
                    yield return new StandingsUpdated { OccurredAtUtc = at, Standings = me.Standings() };
                }

                overAt ??= race.Over ? race.Time : null;
                if (race.Time > overAt + SecondsAfterTheFinish)
                {
                    State = ConnectionState.Connected;
                    yield return new SessionEnded { OccurredAtUtc = at, SessionId = me.Session.SessionId };
                    yield return new ConnectionStateChanged { OccurredAtUtc = at, State = State, Reason = "the race is over" };
                    yield break;
                }
            }
        }

        (Race, DriverView) Grid()
        {
            var grid = new Race(RacePlan.For(options));
            return (grid, new DriverView(options, grid, options.Driver, Guid.CreateVersion7(), start));
        }

        double Due() => (clock.GetUtcNow() - origin).TotalSeconds * options.Speed;
    }
}
