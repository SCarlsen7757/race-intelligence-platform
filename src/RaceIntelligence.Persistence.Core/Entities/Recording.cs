using System.Text.Json;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.Core.Entities;

/// <summary>
/// What one driver's collector recorded of a <see cref="Entities.Session"/>: who drove, the car, and the
/// simulator build and capabilities that were in effect for every <see cref="Lap"/> and sample of it.
/// </summary>
/// <remarks>
/// The persisted form of what is the collector's own in <see cref="RaceIntelligence.Core.Sessions.SessionInfo"/>.
/// Every reference (driver, car, game version) is a foreign key rather than a name, resolved once via
/// the <c>Repositories/</c> resolve-or-create helpers when the recording is first persisted.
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

    /// <summary>The car that its telemetry comes from, as <see cref="RaceIntelligence.Core.Storage.SessionEntry.EntryNumber"/>.</summary>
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

    /// <summary>The driver, if known.</summary>
    public Guid? DriverId { get; set; }

    public Driver? Driver { get; set; }

    /// <summary>
    /// The player/driver name as reported for <i>this</i> recording, if known. Kept alongside
    /// <see cref="DriverId"/> because <see cref="Entities.Driver.DisplayName"/> tracks the driver's
    /// latest name and is rewritten on rename — this is what preserves the name actually in use at
    /// the time the session ran.
    /// </summary>
    public string? PlayerName { get; set; }

    /// <summary>
    /// The person whose collector key made this recording, and the only one who may add to it.
    /// An id from the identity service, which has its own database, so there is no foreign key.
    /// </summary>
    public Guid UploaderId { get; set; }

    /// <summary>The session was driven with a simulator account known not to be the uploader's.</summary>
    public bool DriverMismatch { get; set; }

    /// <summary>The car driven, if known.</summary>
    public Guid? CarId { get; set; }

    public Car? Car { get; set; }

    /// <summary>
    /// The sim's own internal identifier for the car driven, if known. Populated even when
    /// <see cref="CarId"/> isn't — some sims expose only numeric car/class/manufacturer ids with
    /// no in-process way to resolve them to names, so this is stored raw rather than dropped.
    /// </summary>
    public string? SimCarId { get; set; }

    /// <summary>The sim's own internal identifier for the car's class, if known. See <see cref="SimCarId"/>.</summary>
    public string? SimCarClassId { get; set; }

    /// <summary>The sim's own internal identifier for the car's manufacturer, if known. See <see cref="SimCarId"/>.</summary>
    public string? SimManufacturerId { get; set; }

    /// <summary>
    /// The capabilities available from this recording's source, stored as the raw <see cref="ulong"/>
    /// flags bit pattern reinterpreted into a <c>bigint</c> column. See
    /// <c>Converters/SimCapabilitiesConverter.cs</c>.
    /// </summary>
    public SimCapabilities Capabilities { get; set; }

    /// <summary>
    /// The schema/shape version of the canonical telemetry model this recording's samples conform
    /// to, independent of <see cref="GameVersionId"/> — bumped only when the platform's own
    /// canonical model changes.
    /// </summary>
    public int SchemaVersion { get; set; }

    /// <summary>The simulator's own session details, stored as jsonb. See <see cref="SessionInfo.Details"/>.</summary>
    public JsonElement? Details { get; set; }

    /// <summary>When the collector began. A driver who joins late has a later one than the session.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When the collector stopped, if it said so.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>The laps of the driver.</summary>
    public ICollection<Lap> Laps { get; set; } = new List<Lap>();

    // No telemetry navigation. The sample is the simulator's own type in the simulator's own
    // assembly, and this one is shared; the foreign key is configured from that side instead.
}
