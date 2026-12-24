using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Reads a recording's telemetry in the order it was recorded, to play it again.</summary>
public interface IPlaybackReader
{
    /// <summary>When the recording begins and ends, or null when there is no telemetry.</summary>
    Task<(DateTimeOffset First, DateTimeOffset Last)?> FindSpanAsync(Guid recordingId, CancellationToken ct);

    /// <summary>The samples that follow one, or the first of the recording.</summary>
    Task<IReadOnlyList<RaceRoomTelemetrySample>> ReadSamplesAsync(
        Guid recordingId, RaceRoomTelemetrySample? after, int limit, CancellationToken ct);

    /// <summary>The temperature limits of every tyre that was used.</summary>
    Task<IReadOnlyList<OperatingWindow>> ListOperatingWindowsAsync(Guid recordingId, CancellationToken ct);
}
