using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Reads a recording's telemetry in the order it was recorded, to play it again.</summary>
public interface IPlaybackReader
{
    /// <summary>When the first and the last sample of a recording were taken, or null when there are none.</summary>
    Task<(DateTimeOffset First, DateTimeOffset Last)?> FindSpanAsync(Guid recordingId, CancellationToken ct);

    /// <summary>When the timing of a session begins and ends, in its own time. Null when there is none.</summary>
    Task<(DateTimeOffset First, DateTimeOffset Last)?> FindTimingSpanAsync(Guid sessionId, CancellationToken ct);

    /// <summary>The samples that follow one, or the first of the recording.</summary>
    Task<IReadOnlyList<RaceRoomTelemetrySample>> ReadSamplesAsync(
        Guid recordingId, RaceRoomTelemetrySample? after, int limit, CancellationToken ct);

    /// <summary>The temperature limits of every tyre that was used.</summary>
    Task<IReadOnlyList<OperatingWindow>> ListOperatingWindowsAsync(Guid recordingId, CancellationToken ct);
}
