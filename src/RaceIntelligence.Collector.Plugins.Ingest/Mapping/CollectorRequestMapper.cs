using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Mapping;

namespace RaceIntelligence.Collector.Plugins.Ingest.Mapping;

/// <summary>
/// Converts canonical Core <see cref="SessionInfo"/>/<see cref="LapInfo"/> into the wire request
/// DTOs the ingest API accepts.
/// </summary>
/// <remarks>
/// <c>RaceIntelligence.Ingest.Contracts.Mapping</c> ships both directions of
/// <c>GameVersionDto</c> — reused here via
/// <see cref="GameVersionContractMapper.ToDto"/> rather than duplicated — but only the
/// DTO-to-Core direction for sessions and laps (the direction the ingest API itself needs). The
/// collector is the only component that ever needs the reverse, Core-to-DTO direction for a
/// session or lap, so that half of the mapping lives here instead of adding an unused-by-the-API
/// direction to a shared contracts project.
/// </remarks>
internal static class CollectorRequestMapper
{
    /// <summary>Builds the <c>POST /api/v1/recordings</c> request body for a newly started session.</summary>
    public static RecordingCreateRequest ToRecordingCreateRequest(SessionInfo session) => new(
        SchemaVersion.Current,
        session.RecordingId,
        GameVersionContractMapper.ToDto(session.GameVersion),
        (ulong)session.Capabilities,
        session.TrackName,
        session.LayoutName,
        session.LayoutLengthMeters,
        (int)session.SessionType,
        session.SessionIteration,
        session.StartedAtUtc,
        session.PlayerName,
        session.CarName,
        session.CarClassName,
        session.ManufacturerName,
        session.Details,
        session.SimCarId,
        session.SimCarClassId,
        session.SimManufacturerId,
        session.SimDriverId);

    /// <summary>
    /// Builds the <c>PATCH /api/v1/recordings/{id}</c> request body that records a session's end
    /// time. Every other field is left <see langword="null"/> ("leave unchanged") — the collector
    /// performs no analysis, so it has nothing else to report about a session once it ends.
    /// </summary>
    public static RecordingUpdateRequest ToRecordingEndedRequest(DateTimeOffset endedAtUtc) => new(
        SchemaVersion.Current,
        endedAtUtc);

    /// <summary>Builds the <c>POST /api/v1/recordings/{id}/laps</c> request body for a completed lap.</summary>
    public static LapCompletedRequest ToLapCompletedRequest(LapInfo lap) => new(
        SchemaVersion.Current,
        lap.LapNumber,
        lap.LapTime,
        lap.IsValid,
        lap.Details);
}
