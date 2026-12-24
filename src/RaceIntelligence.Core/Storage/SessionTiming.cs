using MessagePack;
using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

// The timing of a whole field, as it is uploaded, stored and read back. One shape for all three.
// Lap times and gaps are in milliseconds.

/// <summary>A driver in a car, for as long as both stay the same.</summary>
/// <remarks>
/// The simulator's account id is left out on purpose. These people have not asked to be recorded.
/// </remarks>
[MessagePackObject]
public sealed record TimingEntry
{
    /// <summary>Given by the collector, and only means something within its session.</summary>
    [Key(0)]
    public required int EntryNumber { get; init; }

    /// <summary>Whether this is the car that the session's telemetry comes from.</summary>
    [Key(1)]
    public required bool IsLocal { get; init; }

    [Key(2)]
    public required string DisplayName { get; init; }

    [Key(3)]
    public int? CarNumber { get; init; }

    [Key(4)]
    public string? SimCarId { get; init; }

    [Key(5)]
    public string? SimCarClassId { get; init; }

    [Key(6)]
    public string? SimManufacturerId { get; init; }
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

/// <summary>One car at one moment. The fields are those of <see cref="DriverStanding"/>.</summary>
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
    public float? PreviousLapTimeMs { get; init; }

    [Key(8)]
    public float? BestLapTimeMs { get; init; }

    [Key(9)]
    public bool? CurrentLapValid { get; init; }

    [Key(10)]
    public float?[] CurrentSectorTimesMs { get; init; } = [];

    [Key(11)]
    public float?[] PreviousSectorTimesMs { get; init; } = [];

    [Key(12)]
    public float?[] BestSectorTimesMs { get; init; } = [];

    [Key(13)]
    public float? GapToCarAheadMs { get; init; }

    [Key(14)]
    public float? GapToCarBehindMs { get; init; }

    [Key(15)]
    public bool? InPitLane { get; init; }

    [Key(16)]
    public PitLaneState PitLaneState { get; init; } = PitLaneState.Unavailable;

    [Key(17)]
    public PitStopStatus PitStopStatus { get; init; } = PitStopStatus.Unavailable;

    [Key(18)]
    public int? PitStopCount { get; init; }

    [Key(19)]
    public DriverFinishStatus FinishStatus { get; init; } = DriverFinishStatus.Unavailable;

    [Key(20)]
    public int? PenaltyCount { get; init; }
}
