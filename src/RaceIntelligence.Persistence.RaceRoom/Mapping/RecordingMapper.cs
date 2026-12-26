using RaceIntelligence.Core.Storage;
using CoreSessions = RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.RaceRoom.Mapping;

/// <summary>Maps the canonical <see cref="CoreSessions.SessionInfo"/> to its persisted row shapes.</summary>
public static class RecordingMapper
{
    /// <summary>What is the same for everybody in the session.</summary>
    /// <param name="info">The session as the first collector reported it.</param>
    /// <param name="trackLayoutId">The <c>track_layouts</c> row of the layout, if it is known.</param>
    public static Entities.Session ToSession(CoreSessions.SessionInfo info, int? trackLayoutId) => new()
    {
        Id = info.RecordingId,
        TrackLayoutId = trackLayoutId,
        LayoutLengthMeters = info.LayoutLengthMeters is > 0 and var length ? length : null,
        SessionType = info.SessionType,
        Iteration = info.SessionIteration,
        StartedAt = info.StartedAtUtc,
    };

    /// <summary>The driver's own car, as far as it is known before there is any timing.</summary>
    /// <param name="info">The session as this collector reported it.</param>
    /// <param name="driverId">The <c>drivers</c> row of who drove.</param>
    public static SessionEntry ToEntry(CoreSessions.SessionInfo info, Guid driverId) => new()
    {
        EntryNumber = SessionEntry.Own,
        DriverId = driverId,
        SimCarId = info.SimCarId,
        SimCarClassId = info.SimCarClassId,
        SimManufacturerId = info.SimManufacturerId,
        SimLiveryId = info.SimLiveryId,
    };

    /// <summary>
    /// What one collector has to say about a session. The rows it points at must be there already.
    /// </summary>
    /// <param name="info">The session as this collector reported it.</param>
    /// <param name="sessionId">The session that was recorded.</param>
    /// <param name="gameVersionId">The <c>game_versions</c> row for <see cref="CoreSessions.SessionInfo.GameVersion"/>.</param>
    /// <param name="schemaVersion">The canonical telemetry model's schema version its samples conform to.</param>
    /// <param name="uploader">Whose recording it is.</param>
    public static Entities.Recording ToRecording(
        CoreSessions.SessionInfo info,
        Guid sessionId,
        Guid gameVersionId,
        int schemaVersion,
        RecordingUploader uploader) => new()
        {
            Id = info.RecordingId,
            SessionId = sessionId,
            EntryNumber = SessionEntry.Own,
            GameVersionId = gameVersionId,
            UploaderId = uploader.PersonId,
            DriverMismatch = uploader.DriverMismatch,
            SchemaVersion = schemaVersion,
            Details = info.Details,
            StartedAt = info.StartedAtUtc,
        };
}
