using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>
/// A stored session with everybody who recorded it, played from its beginning to its end. They all go by the
/// time of the session, so they are together as they were on the track.
/// </summary>
internal sealed class RecordedSession
{
    /// <summary>Without timing for this long, only the cars of those who recorded are known.</summary>
    private static readonly TimeSpan TimingLasts = TimeSpan.FromSeconds(3);

    private readonly AheadReader<TimingSnapshot> _timing;
    private readonly Dictionary<int, CarHistory> _cars;
    private readonly bool _extraLap;
    private readonly bool _recordedAlone;

    /// <param name="session">What is played.</param>
    /// <param name="cars">Everybody in the timing. Empty when only the driver's own car was saved.</param>
    /// <param name="recorded">The recordings with telemetry. At least one.</param>
    /// <param name="samplesOf">Reads the samples of one.</param>
    /// <param name="timing">Reads the timing.</param>
    public RecordedSession(
        StoredSession session,
        IReadOnlyList<TimedCar> cars,
        IReadOnlyList<StoredTelemetry> recorded,
        Func<StoredRecording, AheadReader<RaceRoomTelemetrySample>> samplesOf,
        AheadReader<TimingSnapshot> timing)
    {
        _timing = timing;
        _cars = cars.ToDictionary(car => car.Entry.EntryNumber, car => new CarHistory(car));
        _extraLap = recorded.Any(one =>
            RaceRoomDetails.FromJson<RaceRoomSessionDetails>(one.Recording.Details)?.SessionLengthFormat == 2);
        _recordedAlone = session.Recordings.Count <= 1;
        Recordings =
        [
            .. recorded.Select(one =>
            {
                var recording = one.Recording;
                var entry = _cars.GetValueOrDefault(recording.EntryNumber)?.Entry;
                return new Recording(
                    session,
                    one,
                    samplesOf(recording),
                    entry?.DisplayName ?? recording.DriverName ?? "Driver",
                    // A car that was stored without a driver is not in the timing here, so nobody else has this.
                    IdOf(entry?.DriverId ?? recording.DriverId ?? recording.RecordingId));
            }),
        ];
        Drivers =
        [
            .. recorded.Zip(Recordings, (one, recording) => new ReplayDriver(one.Recording.EntryNumber, recording.Session.SimDriverId))
                .Concat(cars.Where(car => car.Entry.DriverId is not null)
                    .Select(car => new ReplayDriver(car.Entry.EntryNumber, IdOf(car.Entry.DriverId!.Value))))
                .DistinctBy(driver => driver.EntryNumber),
        ];
    }

    public IReadOnlyList<Recording> Recordings { get; }

    /// <summary>Those with telemetry first. Somebody who began again is here once for each entry.</summary>
    public IReadOnlyList<ReplayDriver> Drivers { get; }

    /// <summary>What a driver is known by in a replay: our own id, as the simulator's is not for everybody who watches.</summary>
    public static string IdOf(Guid driverId) => driverId.ToString("N");

    /// <summary>The next moment that something was recorded. Null at the end.</summary>
    public DateTimeOffset? NextTime => Recordings.Select(recording => recording.NextTime).Append(_timing.NextTime).Min();

    public async ValueTask MoveToAsync(DateTimeOffset time, CancellationToken ct)
    {
        await _timing.MoveToAsync(time, ct).ConfigureAwait(false);
        foreach (var recording in Recordings)
        {
            await recording.MoveToAsync(time, ct).ConfigureAwait(false);
        }
    }

    public SessionClock? ClockAt(DateTimeOffset time) => _timing.Current is { SecondsRemaining: { } seconds } snapshot
        ? new SessionClock((float)Math.Max(0, seconds - (time - snapshot.CapturedAtUtc).TotalSeconds), _extraLap)
        : null;

    /// <param name="time">In the time of the session.</param>
    /// <param name="driving">Who is recording. Their own cars are shown when the timing does not have them.</param>
    public SessionStandings? StandingsAt(DateTimeOffset time, IReadOnlyList<Recording> driving)
    {
        var own = driving.Select(recording => recording.OwnCarAt(time)).OfType<SessionStandings>().ToList();
        if (_timing.Current is { } snapshot && time - snapshot.CapturedAtUtc <= TimingLasts)
        {
            var timed = StoredTiming.At(Recordings[0].Session.RecordingId, _cars, snapshot, _timing.Next, time);
            return timed with { Drivers = EachOnce(timed.Drivers.Concat(own.SelectMany(standings => standings.Drivers))) };
        }

        return own.Count == 0 ? null : own[0] with
        {
            // Every computer has a game clock of its own.
            SimulationTime = _recordedAlone ? own[0].SimulationTime : null,
            Drivers = EachOnce(own.SelectMany(standings => standings.Drivers)),
        };
    }

    /// <summary>One driver can have recorded with two computers, or have two entries. The hub only takes everybody once.</summary>
    private static IReadOnlyList<DriverStanding> EachOnce(IEnumerable<DriverStanding> drivers) => [.. drivers.DistinctBy(driver => driver.SimDriverId)];
}
