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
    // A session that began longer ago than this after its end is over for certain.
    private const double LongestLastLap = 900;

    public GameVersionIdentity? Version => DriverView.Version;

    public SimCapabilities Capabilities => RaceRoomGame.Capabilities;

    public ConnectionState State { get; private set; } = ConnectionState.Connected;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public async IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var start = options.Start?.ToUniversalTime() ?? clock.GetUtcNow();
        var origin = start;
        DriverView? me = null;
        var weekend = new Weekend(options);
        if (Due() > options.Sessions.Sum(session => session.Seconds + LongestLastLap) || !Join())
        {
            // Nobody can join it any more, so this drives it once more.
            weekend = new Weekend(options);
            Next();
            origin = clock.GetUtcNow();
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16), clock);
        do
        {
            // The first one may have begun already, and the others begin after a break.
            while (Due() < weekend.Began)
            {
                await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
            }

            var race = weekend.Race;
            State = ConnectionState.InSession;
            me!.Join();
            yield return new ConnectionStateChanged { OccurredAtUtc = me.Now, State = State };
            yield return new SessionStarted { OccurredAtUtc = me.Now, Session = me.Session };

            var nextStandings = race.Time;
            var on = true;
            while (on)
            {
                await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
                var due = Due();
                while (on && weekend.Time < due)
                {
                    on = weekend.Advance();
                    me.Advance();
                    var at = me.Now;
                    while (me.NextSample() is { } sample)
                    {
                        yield return new TelemetrySampleReceived<RaceRoomReading> { OccurredAtUtc = sample.Timestamp, Sample = sample };
                    }

                    if (me.NextLap() is { } lap)
                    {
                        yield return new LapCompleted { OccurredAtUtc = at, Lap = lap };
                    }

                    if (race.Time >= nextStandings)
                    {
                        nextStandings += standingsInterval > TimeSpan.Zero ? standingsInterval.TotalSeconds : 0.1;
                        yield return new StandingsUpdated { OccurredAtUtc = at, Standings = me.Standings() };
                    }
                }
            }

            State = ConnectionState.Connected;
            yield return new SessionEnded { OccurredAtUtc = me.Now, SessionId = me.Session.SessionId };
            yield return new ConnectionStateChanged { OccurredAtUtc = me.Now, State = State, Reason = "the session is over" };
        }
        while (Next());

        double Due() => (clock.GetUtcNow() - origin).TotalSeconds * options.Speed;

        bool Next()
        {
            var more = weekend.Next();
            me = more ? new DriverView(options, weekend.Race, options.Driver, Guid.CreateVersion7(), start + TimeSpan.FromSeconds(weekend.Began)) : me;
            return more;
        }

        // Somebody who joins later has not seen what happened before.
        bool Join()
        {
            while (Next())
            {
                var on = true;
                while (on && weekend.Time < Due())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    on = weekend.Advance();
                    me!.Advance();
                }

                if (on)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
