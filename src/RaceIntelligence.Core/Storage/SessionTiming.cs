using MessagePack;
using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

// The timing of a whole field, as it is uploaded, stored and read back. One shape for all three.
// Lap times and gaps are in milliseconds.

/// <summary>A driver in a car, for as long as both stay the same, and how the session went for them.</summary>
/// <remarks>
/// The simulator's account id is left out on purpose. These people have not asked to be recorded.
/// </remarks>
[MessagePackObject]
public sealed record SessionEntry
{
    /// <summary>What a collector calls the car that its telemetry comes from.</summary>
    public const int Own = 0;

    /// <summary>Given by the collector, and only means something within its session.</summary>
    [Key(0)]
    public required int EntryNumber { get; init; }

    [Key(1)]
    public required string DisplayName { get; init; }

    [Key(2)]
    public int? CarNumber { get; init; }

    [Key(3)]
    public string? SimCarId { get; init; }

    [Key(4)]
    public string? SimCarClassId { get; init; }

    [Key(5)]
    public string? SimManufacturerId { get; init; }

    /// <summary>When it was last in the timing. Null when it never was, so that only its telemetry is known.</summary>
    [Key(6)]
    public DateTimeOffset? LastSeenAtUtc { get; init; }

    /// <summary>The last that was reported.</summary>
    [Key(7)]
    public int? Position { get; init; }

    [Key(8)]
    public int? PositionInClass { get; init; }

    /// <summary>Null when the car was not seen before the end of its first lap.</summary>
    [Key(9)]
    public int? GridPosition { get; init; }

    /// <summary>
    /// Also those from before anybody recorded. A driver who starts again counts from zero, and a
    /// <see cref="TimedLap"/> with a higher number is from before that.
    /// </summary>
    [Key(10)]
    public int? CompletedLaps { get; init; }

    /// <summary>How many times it was seen in the pits. Like the laps, a <see cref="PitVisit"/> beyond it is an old one.</summary>
    [Key(11)]
    public int PitVisitCount { get; init; }

    [Key(12)]
    public DriverFinishStatus FinishStatus { get; init; } = DriverFinishStatus.Unavailable;

    /// <summary>The best lap from before anybody recorded. The others are in <see cref="TimedLap"/>.</summary>
    [Key(13)]
    public float? EarlierBestLapTimeMs { get; init; }

    /// <summary>Cumulative, so the last is the whole lap.</summary>
    [Key(14)]
    public float?[] EarlierBestSectorTimesMs { get; init; } = [];

    /// <summary>When it was first seen, or started again. Nothing is known of its laps from before that.</summary>
    [Key(15)]
    public DateTimeOffset? CountedFromUtc { get; init; }
}

/// <summary>One completed lap of any car. What was not seen of it is null.</summary>
[MessagePackObject]
public sealed record TimedLap
{
    [Key(0)]
    public required int EntryNumber { get; init; }

    [Key(1)]
    public required int LapNumber { get; init; }

    /// <summary>
    /// When it ended, in time that stands still while the game is paused. Counted from when the first
    /// <see cref="TimingSnapshot"/> was captured.
    /// </summary>
    [Key(2)]
    public DateTimeOffset? CrossedAtUtc { get; init; }

    /// <summary>At the end of it.</summary>
    [Key(3)]
    public int? Position { get; init; }

    [Key(4)]
    public float? LapTimeMs { get; init; }

    /// <summary>Cumulative, so the last is the whole lap.</summary>
    [Key(5)]
    public float?[] SectorTimesMs { get; init; } = [];

    [Key(6)]
    public bool? IsValid { get; init; }
}

/// <summary>One time through the pit lane, seen from one end to the other.</summary>
[MessagePackObject]
public sealed record PitVisit
{
    [Key(0)]
    public required int EntryNumber { get; init; }

    /// <summary>Counts up from zero for each car.</summary>
    [Key(1)]
    public required int VisitNumber { get; init; }

    /// <summary>The lap it came in on.</summary>
    [Key(2)]
    public required int InLap { get; init; }

    /// <summary>The lap it went out on.</summary>
    [Key(3)]
    public required int OutLap { get; init; }

    /// <summary>How long it was in the pit lane.</summary>
    [Key(4)]
    public required double Seconds { get; init; }

    /// <summary>Whether it stood still.</summary>
    [Key(5)]
    public required bool Stopped { get; init; }
}

/// <summary>The whole field at one moment.</summary>
[MessagePackObject]
public sealed record TimingSnapshot
{
    /// <summary>Counts up from zero in each session, so that one that is sent twice is stored once.</summary>
    [Key(0)]
    public required int SnapshotNumber { get; init; }

    [Key(1)]
    public required DateTimeOffset CapturedAtUtc { get; init; }

    [Key(2)]
    public double? SimulationTime { get; init; }

    [Key(3)]
    public double? SecondsRemaining { get; init; }

    [Key(4)]
    public int? RaceLengthLaps { get; init; }

    [Key(5)]
    public double? RaceLengthSeconds { get; init; }

    [Key(6)]
    public RaceLengthUnit RaceLengthUnit { get; init; }

    [Key(7)]
    public PitWindowStatus PitWindowStatus { get; init; } = PitWindowStatus.Unavailable;

    [Key(8)]
    public int? PitWindowStart { get; init; }

    [Key(9)]
    public int? PitWindowEnd { get; init; }

    [Key(10)]
    public PitWindowUnit PitWindowUnit { get; init; }

    /// <summary>One per sector. See <see cref="TrackSector.Start"/>.</summary>
    [Key(11)]
    public float?[] SectorStarts { get; init; } = [];

    /// <summary>One per sector. See <see cref="TrackSector.Yellow"/>.</summary>
    [Key(12)]
    public bool?[] SectorYellows { get; init; } = [];

    [Key(13)]
    public required List<TimingCar> Cars { get; init; }
}

/// <summary>One car at one moment. Its last and its best lap are in <see cref="TimedLap"/>.</summary>
[MessagePackObject]
public sealed record TimingCar
{
    [Key(0)]
    public required int EntryNumber { get; init; }

    [Key(1)]
    public int? Position { get; init; }

    [Key(2)]
    public int? PositionInClass { get; init; }

    [Key(3)]
    public int? CompletedLaps { get; init; }

    [Key(4)]
    public float? TrackPositionFraction { get; init; }

    [Key(5)]
    public int? Sector { get; init; }

    [Key(6)]
    public float? CurrentLapTimeMs { get; init; }

    [Key(7)]
    public bool? CurrentLapValid { get; init; }

    [Key(8)]
    public float?[] CurrentSectorTimesMs { get; init; } = [];

    [Key(9)]
    public float? GapToCarAheadMs { get; init; }

    [Key(10)]
    public float? GapToCarBehindMs { get; init; }

    [Key(11)]
    public bool? InPitLane { get; init; }

    [Key(12)]
    public PitLaneState PitLaneState { get; init; } = PitLaneState.Unavailable;

    [Key(13)]
    public PitStopStatus PitStopStatus { get; init; } = PitStopStatus.Unavailable;

    [Key(14)]
    public int? PitStopCount { get; init; }

    [Key(15)]
    public DriverFinishStatus FinishStatus { get; init; } = DriverFinishStatus.Unavailable;

    [Key(16)]
    public int? PenaltyCount { get; init; }
}
