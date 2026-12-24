namespace RaceIntelligence.Persistence.Core.Entities;

/// <summary>One completed lap of any car in a session, whoever recorded it. What is not known of it is null.</summary>
/// <remarks>
/// It is put together from two reports, which come in any order. The timing of the whole field has every lap
/// (<see cref="RaceIntelligence.Core.Storage.TimedLap"/>). A driver's own collector knows more about their own
/// (<see cref="RaceIntelligence.Core.Sessions.LapInfo"/>), and it decides what they both report.
/// </remarks>
public sealed class Lap
{
    /// <summary>Part of the composite primary key.</summary>
    public Guid SessionId { get; set; }

    /// <summary>The car, as <see cref="RaceIntelligence.Core.Storage.SessionEntry.EntryNumber"/>. Part of the composite primary key.</summary>
    public int EntryNumber { get; set; }

    /// <summary>The number that the simulator gave it. Part of the composite primary key.</summary>
    public int LapNumber { get; set; }

    /// <summary>The recording that has its telemetry. Null for a driver who did not record it.</summary>
    public Guid? RecordingId { get; set; }

    public Recording? Recording { get; set; }

    /// <summary>Total lap time, if the lap was completed.</summary>
    public TimeSpan? LapTime { get; set; }

    /// <summary>See <see cref="RaceIntelligence.Core.Storage.TimedLap.SectorTimesMs"/>.</summary>
    public float?[] SectorTimesMs { get; set; } = [];

    /// <summary>
    /// A 0..1 score describing how representative this lap is for modelling purposes, computed
    /// later by the Analysis Engine. Always <see langword="null"/> when first written by the
    /// collector, which performs no analysis.
    /// </summary>
    public float? QualityScore { get; set; }

    /// <summary>Whether the simulator considered this a valid lap (e.g. not cut, not aborted).</summary>
    public bool? IsValid { get; set; }

    /// <summary>The position at the end of it.</summary>
    public int? Position { get; set; }

    /// <summary>When it ended, by the clock of the session.</summary>
    public DateTimeOffset? CrossedAt { get; set; }

    /// <summary>See <see cref="RaceIntelligence.Core.Storage.TimedLap.GameSeconds"/>.</summary>
    public double? GameSeconds { get; set; }

    /// <summary>
    /// The recording whose timing this is from. When several saw the lap, the first one's is kept, whoever uploads
    /// first. Null as long as only the driver's own collector has reported it.
    /// </summary>
    public Guid? TimedBy { get; set; }
}
