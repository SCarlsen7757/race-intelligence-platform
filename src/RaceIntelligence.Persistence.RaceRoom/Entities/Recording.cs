namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>
/// What one driver's collector recorded of a <see cref="Entities.Session"/>, and the simulator build that was in
/// effect for every <see cref="Lap"/> and sample of it. Who drove and in which car is in the entry that it points at.
/// </summary>
/// <remarks>
/// The persisted form of what is the collector's own in <see cref="RaceIntelligence.Core.Sessions.SessionInfo"/>.
/// </remarks>
public sealed class Recording
{
    /// <summary>
    /// Primary key. The id that the collector gave out, because it sends telemetry before it knows
    /// whether the recording has been stored.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>The session that was recorded.</summary>
    public Guid SessionId { get; set; }

    public Session? Session { get; set; }

    /// <summary>The car that its telemetry comes from, which also says who drove, as <see cref="RaceIntelligence.Core.Storage.SessionEntry.EntryNumber"/>.</summary>
    public int EntryNumber { get; set; }

    /// <summary>
    /// How far the clock of this computer is ahead of that of the session, which is the clock of its first recording.
    /// Nothing that belongs to the recording is changed for it, so telemetry has to be compared with this in mind.
    /// </summary>
    public TimeSpan ClockAhead { get; set; }

    /// <summary>The last timing that was received, whether it was stored or somebody else already had that moment.</summary>
    public int? LastSnapshotNumber { get; set; }

    /// <summary>The exact game build / telemetry API version / connector version that produced this recording.</summary>
    public Guid GameVersionId { get; set; }

    public GameVersion? GameVersion { get; set; }

    /// <summary>
    /// The person whose collector key made this recording, and the only one who may add to it.
    /// An id from the identity service, which has its own database, so there is no foreign key.
    /// </summary>
    public Guid UploaderId { get; set; }

    /// <summary>The session was driven with a simulator account known not to be the uploader's.</summary>
    public bool DriverMismatch { get; set; }

    /// <summary>
    /// The schema/shape version of the canonical telemetry model this recording's samples conform
    /// to, independent of <see cref="GameVersionId"/> — bumped only when the platform's own
    /// canonical model changes.
    /// </summary>
    public int SchemaVersion { get; set; }

    /// <summary>RaceRoom's code for who drives the car: the player, the game, somebody else or a replay.</summary>
    public int? ControlType { get; set; }

    /// <summary>RaceRoom's number of the car in this session.</summary>
    public int? SlotId { get; set; }

    /// <summary>RaceRoom's code: combustion, electric or both.</summary>
    public int? EngineType { get; set; }

    /// <summary>When the collector began. A driver who joins late has a later one than the session.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When the collector stopped, if it said so.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>The laps of the driver.</summary>
    public ICollection<Lap> Laps { get; set; } = [];
}
