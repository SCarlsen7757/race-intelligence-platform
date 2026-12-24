using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Replay.RaceRoom.Playback;

namespace RaceIntelligence.Replay.RaceRoom.Tests.Support;

/// <summary>A short session of two cars on a lap of 20 seconds. The driver's car is number 1.</summary>
internal static class Recorded
{
    public const double LapSeconds = 20;

    public static readonly Guid RecordingId = Guid.Parse("0198b1f0-0000-7000-8000-000000000001");

    public static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    public static RaceRoomTelemetrySample Sample(double seconds) => new()
    {
        RecordingId = RecordingId,
        SequenceNumber = (long)Math.Round(seconds * 50),
        Timestamp = At(seconds),
        SimulationTime = 100 + seconds,
        LapNumber = (int)(seconds / LapSeconds) + 1,
        TrackPositionFraction = (float)(seconds / LapSeconds % 1),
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
        new SessionEntry { EntryNumber = number, DisplayName = $"Driver {number}", CompletedLaps = laps },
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

    public static RecordedSession Session(bool timing) => new()
    {
        Session = new StoredRecording
        {
            SessionId = Guid.CreateVersion7(),
            RecordingId = RecordingId,
            EntryNumber = 1,
            StartedAtUtc = Start,
            PlayerName = "Driver 1",
            SessionType = SessionType.Race,
            LapCount = 0,
            SampleCount = 0,
        },
        Laps =
        [
            new LapInfo { RecordingId = RecordingId, LapNumber = 1, LapTime = TimeSpan.FromSeconds(20), IsValid = true },
            new LapInfo { RecordingId = RecordingId, LapNumber = 2, LapTime = TimeSpan.FromSeconds(19), IsValid = false },
        ],
        Cars = timing ? [Driver(1), Driver(2)] : [],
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

    public static Recording Recording(IReadOnlyList<RaceRoomTelemetrySample> samples, IReadOnlyList<TimingSnapshot> timing) =>
        new(Session(timing.Count > 0), Read(samples, sample => sample.Timestamp), Read(timing, snapshot => snapshot.CapturedAtUtc));

    /// <summary>50 samples and two snapshots a second.</summary>
    public static Recording Recording(double seconds, bool timing = true) => Recording(
        [.. Enumerable.Range(0, (int)(seconds * 50) + 1).Select(i => Sample(i / 50.0))],
        timing ? [.. Enumerable.Range(0, (int)(seconds * 2) + 1).Select(Snapshot)] : []);
}
