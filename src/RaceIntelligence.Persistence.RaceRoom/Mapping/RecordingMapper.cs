using System.Text.Json;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.RaceRoom.Telemetry;
using CoreSessions = RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.RaceRoom.Mapping;

/// <summary>
/// Maps the canonical <see cref="CoreSessions.SessionInfo"/> to its persisted row shapes, and RaceRoom's details to columns and
/// back.
/// </summary>
public static class RecordingMapper
{
    /// <summary>What is the same for everybody in the session.</summary>
    /// <param name="info">The session as the first collector reported it.</param>
    /// <param name="details">Its details.</param>
    /// <param name="trackLayoutId">The <c>track_layouts</c> row of the layout, if it is known.</param>
    public static Entities.Session ToSession(CoreSessions.SessionInfo info, RaceRoomSessionDetails? details, int? trackLayoutId) => new()
    {
        Id = info.RecordingId,
        TrackLayoutId = trackLayoutId,
        LayoutLengthMeters = info.LayoutLengthMeters is > 0 and var length ? length : null,
        SessionType = info.SessionType,
        Iteration = info.SessionIteration,
        FuelUsageRate = Known(details?.FuelUsageRate),
        TyreWearRate = Known(details?.TyreWearRate),
        GameMode = Known(details?.GameMode),
        LengthFormat = Known(details?.SessionLengthFormat),
        NumberOfLaps = Known(details?.NumberOfLaps),
        DurationSeconds = details?.SessionTimeDurationSeconds is >= 0 and var seconds ? seconds : null,
        PitWindowStart = Known(details?.PitWindowStart),
        PitWindowEnd = Known(details?.PitWindowEnd),
        MaxIncidentPoints = Known(details?.MaxIncidentPoints),
        StartedAt = info.StartedAtUtc,
    };

    /// <summary>The driver's own car, as far as it is known before there is any timing.</summary>
    /// <param name="info">The session as this collector reported it.</param>
    /// <param name="details">Its details.</param>
    /// <param name="driverId">The <c>drivers</c> row of who drove.</param>
    public static SessionEntry ToEntry(CoreSessions.SessionInfo info, RaceRoomSessionDetails? details, Guid driverId) => new()
    {
        EntryNumber = SessionEntry.Own,
        DriverId = driverId,
        CarNumber = details?.Vehicle?.CarNumber is >= 0 and var number ? number : null,
        SimCarId = info.SimCarId,
        SimCarClassId = info.SimCarClassId,
        SimManufacturerId = info.SimManufacturerId,
        SimLiveryId = info.SimLiveryId,
    };

    /// <summary>
    /// What one collector has to say about a session. The rows it points at must be there already.
    /// </summary>
    /// <param name="info">The session as this collector reported it.</param>
    /// <param name="details">Its details.</param>
    /// <param name="sessionId">The session that was recorded.</param>
    /// <param name="gameVersionId">The <c>game_versions</c> row for <see cref="CoreSessions.SessionInfo.GameVersion"/>.</param>
    /// <param name="schemaVersion">The canonical telemetry model's schema version its samples conform to.</param>
    /// <param name="uploader">Whose recording it is.</param>
    public static Entities.Recording ToRecording(
        CoreSessions.SessionInfo info,
        RaceRoomSessionDetails? details,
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
            ControlType = Known(details?.ControlType),
            SlotId = Known(details?.Vehicle?.SlotId),
            EngineType = Known(details?.Vehicle?.EngineType),
            StartedAt = info.StartedAtUtc,
        };

    // RaceRoom's -1 is "not available". Two who drove together put together what they know, and it must not hide the other's value.
    private static int? Known(int? value) => value is -1 ? null : value;

    /// <summary>
    /// The same details as were sent, or null when there were none. What was not available is left out, and what the car is comes
    /// from RaceRoom's list.
    /// </summary>
    public static JsonElement? ToDetails(Entities.Session session, Entities.Recording recording, SessionEntry entry, Entities.Car? car, Entities.Livery? livery)
    {
        var vehicle = new RaceRoomVehicleDetails
        {
            CarNumber = entry.CarNumber,
            ClassId = car?.CarClassId,
            ModelId = SimIdConverter.Parse(entry.SimCarId),
            SlotId = recording.SlotId,
            TeamId = livery?.TeamId,
            LiveryId = SimIdConverter.Parse(entry.SimLiveryId),
            ManufacturerId = car?.ManufacturerId,
            EngineType = recording.EngineType,
        };
        var details = new RaceRoomSessionDetails
        {
            FuelUsageRate = session.FuelUsageRate,
            TyreWearRate = session.TyreWearRate,
            GameMode = session.GameMode,
            SessionLengthFormat = session.LengthFormat,
            NumberOfLaps = session.NumberOfLaps,
            SessionTimeDurationSeconds = session.DurationSeconds,
            PitWindowStart = session.PitWindowStart,
            PitWindowEnd = session.PitWindowEnd,
            MaxIncidentPoints = session.MaxIncidentPoints,
            ControlType = recording.ControlType,
            Vehicle = vehicle == new RaceRoomVehicleDetails() ? null : vehicle,
        };
        return details == new RaceRoomSessionDetails() ? null : RaceRoomDetails.ToJson(details);
    }
}
