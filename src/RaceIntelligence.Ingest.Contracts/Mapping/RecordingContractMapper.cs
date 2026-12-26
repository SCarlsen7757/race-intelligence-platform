using CoreSessions = RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Ingest.Contracts.Mapping;

/// <summary>Converts <see cref="RecordingCreateRequest"/>/<see cref="LapCompletedRequest"/> to their canonical Core forms.</summary>
public static class RecordingContractMapper
{
    /// <summary>
    /// Converts a session-create request into its canonical <see cref="CoreSessions.SessionInfo"/>
    /// form. <see cref="RecordingCreateRequest.SessionType"/> is carried on the wire as a raw number, so
    /// the wire contract never depends on the exact enum definition. This is where it becomes the enum again.
    /// </summary>
    public static CoreSessions.SessionInfo ToSessionInfo(RecordingCreateRequest request) => new()
    {
        RecordingId = request.RecordingId,
        GameVersion = GameVersionContractMapper.ToCore(request.GameVersion),
        TrackName = request.TrackName,
        LayoutName = request.LayoutName,
        LayoutLengthMeters = request.LayoutLengthMeters,
        SessionType = (CoreSessions.SessionType)request.SessionType,
        SessionIteration = request.SessionIteration,
        StartedAtUtc = request.StartedAtUtc,
        PlayerName = request.PlayerName,
        SimDriverId = request.SimDriverId,
        SimTrackId = request.SimTrackId,
        SimLayoutId = request.SimLayoutId,
        SimCarId = request.SimCarId,
        SimCarClassId = request.SimCarClassId,
        SimManufacturerId = request.SimManufacturerId,
        SimLiveryId = request.SimLiveryId,
        Details = request.Details,
    };

    /// <summary>Converts a lap-completed request into its canonical <see cref="CoreSessions.LapInfo"/> form.</summary>
    /// <param name="recordingId">The recording the lap belongs to (from the route, not the body).</param>
    /// <param name="request">The lap-completed request body.</param>
    public static CoreSessions.LapInfo ToLapInfo(Guid recordingId, LapCompletedRequest request) => new()
    {
        RecordingId = recordingId,
        LapNumber = request.LapNumber,
        LapTime = request.LapTime,
        IsValid = request.IsValid,
        Details = request.Details,
    };
}
