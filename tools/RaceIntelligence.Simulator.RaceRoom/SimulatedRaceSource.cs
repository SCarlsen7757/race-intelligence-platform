using System.Runtime.CompilerServices;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Stands in for RaceRoom, and reports the simulated race as one of its drivers would see it.</summary>
internal sealed class SimulatedRaceSource(SimulationOptions given, TimeSpan standingsInterval, TimeProvider clock)
    : ITelemetrySource<RaceRoomReading>
{
    // A session that began longer ago than this after its end is over for certain.
    private const double LongestLastLap = 900;

    public GameVersionIdentity? Version => DriverView.Version;

    public SimCapabilities Capabilities => RaceRoomGame.Capabilities;

    public ConnectionState State { get; private set; } = ConnectionState.Connected;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> ReadAllAsync(CancellationToken cancellationToken = default) =>
        given.Session is SessionChoice.Endless
            ? DriveOnAsync(cancellationToken)
            : DriveAsync(given, given.Start?.ToUniversalTime() ?? clock.GetUtcNow(), until: null, cancellationToken);

    private async IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> DriveOnAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        var last = -1;
        while (true)
        {
            // One that is over is not driven once more, because the others don't do that either.
            var (number, began, next) = given.Now(clock.GetUtcNow());
            if (number != last)
            {
                last = number;
                await foreach (var item in DriveAsync(given.Number(number), began, next, cancellationToken).ConfigureAwait(false))
                {
                    yield return item;
                }
            }
            else
            {
                await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <param name="until">
    /// When the next weekend begins. A computer that slept past it leaves this one, so that it is with the others
    /// again. Without a next one, it begins again now if it is over already.
    /// </param>
    private async IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> DriveAsync(
        SimulationOptions options, DateTimeOffset start, DateTimeOffset? until, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var origin = start;
        DriverView? me = null;
        var weekend = new Weekend(options);
        if (Due() > options.Sessions.Sum(session => session.Seconds + LongestLastLap) || !Join())
        {
            if (until is not null)
            {
                yield break;
            }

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

            if (Left())
            {
                yield break;
            }

            var race = weekend.Race;
            State = ConnectionState.InSession;
            me!.Join();
            yield return new ConnectionStateChanged { OccurredAtUtc = me.Now, State = State };
            yield return new SessionStarted { OccurredAtUtc = me.Now, Session = me.Session };

            var between = standingsInterval > TimeSpan.Zero ? standingsInterval.TotalSeconds : 0.1;
            var nextStandings = race.Time + between * me.Moment;
            var on = true;
            while (on)
            {
                await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
                if (Left())
                {
                    break;
                }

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
                        nextStandings += between;
                        yield return new StandingsUpdated { OccurredAtUtc = at, Standings = me.Standings() };
                    }
                }
            }

            State = ConnectionState.Connected;
            yield return new SessionEnded { OccurredAtUtc = me.Now, RecordingId = me.Session.RecordingId };
            yield return new ConnectionStateChanged { OccurredAtUtc = me.Now, State = State, Reason = "the session is over" };
        }
        while (!Left() && Next());

        double Due() => (clock.GetUtcNow() - origin).TotalSeconds * options.Speed;

        bool Left() => clock.GetUtcNow() >= until;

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
