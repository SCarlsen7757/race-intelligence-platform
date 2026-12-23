using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

/// <summary>A stored session with its reference names resolved and its laps and samples counted.</summary>
/// <remarks>
/// Not <see cref="SessionInfo"/>, which is what a collector reports. This is what storage can say
/// afterwards: names come from the current reference data, and the counts exist only once laps and
/// samples have been stored.
/// </remarks>
public sealed record StoredSession
{
    public required Guid SessionId { get; init; }

    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary><see langword="null"/> if the session never recorded an end.</summary>
    public DateTimeOffset? EndedAtUtc { get; init; }

    /// <summary>The driver's current name, which may differ from <see cref="PlayerName"/> after a rename.</summary>
    public string? DriverName { get; init; }

    /// <summary>The name reported for this session.</summary>
    public string? PlayerName { get; init; }

    public string? TrackName { get; init; }

    public string? LayoutName { get; init; }

    public string? CarName { get; init; }

    /// <summary>The simulator's raw code. See <see cref="SessionInfo.SessionType"/>.</summary>
    public required SessionType SessionType { get; init; }

    /// <summary>The simulator's raw code. See <see cref="SessionInfo.FuelUsageRate"/>.</summary>
    public int? FuelUsageRate { get; init; }

    /// <summary>The simulator's raw code. See <see cref="SessionInfo.TyreWearRate"/>.</summary>
    public int? TyreWearRate { get; init; }

    public required int LapCount { get; init; }

    public required int SampleCount { get; init; }
}
