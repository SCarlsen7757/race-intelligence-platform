using RaceIntelligence.Core.Storage;
using CoreSessions = RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.Core.Mapping;

/// <summary>Maps the canonical <see cref="CoreSessions.SessionInfo"/> and <see cref="CoreSessions.LapInfo"/> to their persisted row shapes.</summary>
public static class RecordingMapper
{
    /// <summary>What is the same for everybody in the session.</summary>
    /// <param name="info">The session as the first collector reported it.</param>
    /// <param name="trackLayoutId">The <c>track_layouts</c> row of the layout that it names.</param>
    public static Entities.Session ToSession(CoreSessions.SessionInfo info, Guid trackLayoutId) => new()
    {
        Id = info.RecordingId,
        TrackLayoutId = trackLayoutId,
        SessionType = info.SessionType,
        Iteration = info.SessionIteration,
        StartedAt = info.StartedAtUtc,
    };

    /// <summary>The driver's own car, as far as it is known before there is any timing.</summary>
    /// <param name="info">The session as this collector reported it.</param>
    /// <param name="driverId">The <c>drivers</c> row, if it is known who drove.</param>
    public static SessionEntry ToEntry(CoreSessions.SessionInfo info, Guid? driverId) => new()
    {
        EntryNumber = SessionEntry.Own,
        DriverId = driverId,
        DisplayName = info.PlayerName ?? string.Empty,
        SimCarId = info.SimCarId,
        SimCarClassId = info.SimCarClassId,
        SimManufacturerId = info.SimManufacturerId,
    };

    /// <summary>
    /// What one collector has to say about a session. The rows it points at must already have been resolved
    /// via the <c>Repositories/</c> resolve-or-create helpers, because <see cref="CoreSessions.SessionInfo"/>
    /// only carries names, not ids.
    /// </summary>
    /// <param name="info">The session as this collector reported it.</param>
    /// <param name="sessionId">The session that was recorded.</param>
    /// <param name="gameVersionId">The <c>game_versions</c> row for <see cref="CoreSessions.SessionInfo.GameVersion"/>.</param>
    /// <param name="carId">The <c>cars</c> row, if the car was known.</param>
    /// <param name="schemaVersion">The canonical telemetry model's schema version its samples conform to.</param>
    /// <param name="uploader">Whose recording it is.</param>
    public static Entities.Recording ToRecording(
        CoreSessions.SessionInfo info,
        Guid sessionId,
        Guid gameVersionId,
        Guid? carId,
        int schemaVersion,
        RecordingUploader uploader) => new()
        {
            Id = info.RecordingId,
            SessionId = sessionId,
            EntryNumber = SessionEntry.Own,
            GameVersionId = gameVersionId,
            UploaderId = uploader.PersonId,
            DriverMismatch = uploader.DriverMismatch,
            CarId = carId,
            SimCarId = info.SimCarId,
            SimCarClassId = info.SimCarClassId,
            SimManufacturerId = info.SimManufacturerId,
            Capabilities = info.Capabilities,
            SchemaVersion = schemaVersion,
            Details = info.Details,
            StartedAt = info.StartedAtUtc,
            EndedAt = info.EndedAtUtc,
        };

    /// <summary>Converts a canonical lap summary into its EF entity form.</summary>
    public static Entities.Lap ToEntity(CoreSessions.LapInfo lap) => new()
    {
        RecordingId = lap.RecordingId,
        LapNumber = lap.LapNumber,
        LapTime = lap.LapTime,
        QualityScore = lap.QualityScore,
        IsValid = lap.IsValid,
    };
}
