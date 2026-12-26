using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

/// <summary>One session, with its reference names resolved and everybody who recorded it.</summary>
public sealed record StoredSession
{
    public required Guid SessionId { get; init; }

    /// <summary>When the first recording of it began.</summary>
    public required DateTimeOffset StartedAtUtc { get; init; }

    public string? TrackName { get; init; }

    public string? LayoutName { get; init; }

    /// <summary>The simulator's own id. Sessions with the same one can be compared.</summary>
    public string? LayoutId { get; init; }

    /// <summary>When it was driven. <see langword="null"/> if the simulator did not report a length.</summary>
    public double? LayoutLengthMeters { get; init; }

    /// <summary>The simulator's raw code. See <see cref="SessionInfo.SessionType"/>.</summary>
    public required SessionType SessionType { get; init; }

    /// <summary>In the order they began. There is always at least one.</summary>
    public required IReadOnlyList<StoredRecording> Recordings { get; init; }
}
