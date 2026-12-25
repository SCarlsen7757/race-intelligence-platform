using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Replay.RaceRoom.Playback;

namespace RaceIntelligence.Replay.RaceRoom.Tests.Support;

/// <summary>A short session of two cars on a lap of 20 seconds. The driver's car is number 1.</summary>
internal static class Recorded
{
    public const double LapSeconds = 20;

    public static readonly Guid SessionId = Guid.Parse("0198b1f0-0000-7000-8000-000000000009");

    public static readonly Guid RecordingId = Guid.Parse("0198b1f0-0000-7000-8000-000000000001");

    /// <summary>Our own id of the driver of an entry.</summary>
    public static Guid DriverOf(int entry) => Guid.Parse($"0198b1f0-0000-7000-9000-{entry:D12}");

    public static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    /// <param name="seconds">In the time of the session.</param>
    /// <param name="of">Who took it. The first driver by default, whose laps begin with the session.</param>
    public static RaceRoomTelemetrySample Sample(double seconds, StoredRecording? of = null) => new()
    {
        RecordingId = of?.RecordingId ?? RecordingId,
        SequenceNumber = (long)Math.Round(seconds * 50),
        Timestamp = At(seconds) + (of?.ClockAhead ?? TimeSpan.Zero),
        SimulationTime = 100 + seconds,
        LapNumber = (int)(seconds / LapSeconds) + 1,
        TrackPositionFraction = Car(1, LapSeconds + seconds, behind: of?.EntryNumber == 2 ? 2 : 0).TrackPositionFraction!.Value,
        Position = 1,
        TyreSubtypeFront = 2,
        TyreSubtypeRear = 4,
    };

    public static TimingCar Car(int entry, double seconds, double behind = 0)
    {
        var laps = (seconds - behind) / LapSeconds;
        var completed = (int)Math.Floor(laps);
        return new TimingCar
        {
            EntryNumber = entry,
            Position = entry,
            CompletedLaps = completed,
            TrackPositionFraction = (float)(laps - completed),
            CurrentLapTimeMs = (float)((laps - completed) * LapSeconds * 1000),
        };
    }

    public static TimingSnapshot Snapshot(int number) => new()
    {
        SnapshotNumber = number,
        CapturedAtUtc = At(number * 0.5),
        SimulationTime = 100 + number * 0.5,
        SecondsRemaining = 600 - number * 0.5,
        SectorStarts = [],
        SectorYellows = [],
        // The other car is two seconds behind and starts the recording just before the line.
        Cars = [Car(1, LapSeconds + number * 0.5), Car(2, LapSeconds + number * 0.5, behind: 2)],
    };

    /// <summary>With laps that each took a second less than the one before.</summary>
    public static TimedCar Driver(int number, int laps = 3) => new(
        new SessionEntry { EntryNumber = number, DisplayName = $"Driver {number}", SimDriverId = $"account-{number}", DriverId = DriverOf(number), CompletedLaps = laps },
        RecordingIds: number == 1 ? [Guid.CreateVersion7()] : [],
        [.. Enumerable.Range(1, laps).Select(lap => Lap(number, lap, LapSeconds + 1 - lap))],
        []);

    public static TimedLap Lap(int entry, int number, double? seconds) => new()
    {
        EntryNumber = entry,
        LapNumber = number,
        LapTimeMs = (float?)seconds * 1000,
        SectorTimesMs = [(float?)seconds * 1000],
        IsValid = true,
    };

    public static StoredRecording Stored(int entry = 1, Guid? id = null, double clockAhead = 0) => new()
    {
        SessionId = SessionId,
        RecordingId = id ?? RecordingId,
        EntryNumber = entry,
        ClockAhead = TimeSpan.FromSeconds(clockAhead),
        StartedAtUtc = Start,
        DriverId = DriverOf(entry),
        SimDriverId = $"account-{entry}",
        DriverName = $"Driver {entry}",
        LapCount = 0,
        HasTelemetry = false,
    };

    public static StoredSession Session(params IReadOnlyList<StoredRecording> recordings) => new()
    {
        SessionId = SessionId,
        StartedAtUtc = Start,
        SessionType = SessionType.Race,
        Recordings = recordings,
    };

    public static StoredTelemetry Telemetry(StoredRecording recording, double first, double last) => new()
    {
        Recording = recording,
        First = At(first),
        Last = At(last),
        Laps =
        [
            new LapInfo { RecordingId = recording.RecordingId, LapNumber = 1, LapTime = TimeSpan.FromSeconds(20), IsValid = true },
            new LapInfo { RecordingId = recording.RecordingId, LapNumber = 2, LapTime = TimeSpan.FromSeconds(19), IsValid = false },
        ],
        Windows =
        [
            new OperatingWindow(Corner.FrontLeft, 2, 90, 70, 110, null, null, null),
            new OperatingWindow(Corner.FrontLeft, 4, 95, 75, 115, null, null, null),
            new OperatingWindow(Corner.RearLeft, 4, 91, 71, 111, null, null, null),
        ],
    };

    /// <summary>Reads from a list, a few items at a time.</summary>
    public static AheadReader<T> Read<T>(IReadOnlyList<T> all, Func<T, DateTimeOffset> timeOf, int page = 7)
        where T : class =>
        new(
            (after, _) =>
            {
                var from = after is null ? 0 : all.ToList().IndexOf(after) + 1;
                return Task.FromResult<IReadOnlyList<T>>([.. all.Skip(from).Take(page)]);
            },
            timeOf);

    /// <summary>Recorded by the first driver alone.</summary>
    public static RecordedSession Playing(IReadOnlyList<RaceRoomTelemetrySample> samples, IReadOnlyList<TimingSnapshot> timing) => new(
        Session(Stored()),
        timing.Count > 0 ? [Driver(1), Driver(2)] : [],
        [Telemetry(Stored(), 0, samples.Count == 0 ? 0 : (samples[^1].Timestamp - Start).TotalSeconds)],
        _ => Read(samples, sample => sample.Timestamp),
        Read(timing, snapshot => snapshot.CapturedAtUtc));

    /// <summary>50 samples and two snapshots a second.</summary>
    public static RecordedSession Playing(double seconds, bool timing = true) => Playing(
        [.. Enumerable.Range(0, (int)(seconds * 50) + 1).Select(i => Sample(i / 50.0))],
        timing ? Snapshots(seconds) : []);

    /// <summary>With telemetry from the first to the last second of each. The timing lasts from the beginning to the end.</summary>
    public static RecordedSession Playing(double seconds, bool timing, params IReadOnlyList<(StoredRecording Recording, double First, double Last)> recorded) => new(
        Session([.. recorded.Select(one => one.Recording)]),
        timing ? [Driver(1), Driver(2)] : [],
        [.. recorded.Select(one => Telemetry(one.Recording, one.First, one.Last))],
        recording =>
        {
            var (_, first, last) = recorded.Single(one => one.Recording == recording);
            return Read<RaceRoomTelemetrySample>(
                [.. Enumerable.Range((int)Math.Round(first * 50), (int)Math.Round((last - first) * 50) + 1).Select(i => Sample(i / 50.0, recording))],
                sample => sample.Timestamp);
        },
        Read<TimingSnapshot>(timing ? [.. Snapshots(seconds).Select(snapshot => snapshot with { SimulationTime = null })] : [], snapshot => snapshot.CapturedAtUtc));

    private static IReadOnlyList<TimingSnapshot> Snapshots(double seconds) => [.. Enumerable.Range(0, (int)(seconds * 2) + 1).Select(Snapshot)];
}
