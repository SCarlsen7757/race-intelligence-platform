using System.Text.Json;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;

namespace RaceIntelligence.Core.Sessions;

/// <summary>
/// Describes a single telemetry-collection session: the car, track, simulator build, and
/// capabilities that were in effect for every telemetry sample and
/// <see cref="LapInfo"/> that references it.
/// </summary>
public sealed record SessionInfo
{
    /// <summary>Unique identifier for this session. Referenced by every sample and lap it produced.</summary>
    public required Guid RecordingId { get; init; }

    /// <summary>
    /// The exact game build, telemetry API version, and connector version that produced this
    /// session's data. See <see cref="GameVersionIdentity"/> for why this is recorded per session.
    /// </summary>
    public required GameVersionIdentity GameVersion { get; init; }

    /// <summary>
    /// The capabilities available from this session's source. Check this — never
    /// <see cref="GameVersion"/> — before reading an optional field.
    /// </summary>
    public required SimCapabilities Capabilities { get; init; }

    public required string TrackName { get; init; }

    /// <summary>The specific layout/configuration of the track used.</summary>
    public required string LayoutName { get; init; }

    /// <summary>Length of the layout, in meters, if known.</summary>
    public float? LayoutLengthMeters { get; init; }

    /// <summary>
    /// The simulator's own raw session-type value, reinterpreted through this enum's underlying
    /// type. It is <b>not</b> normalised to the named <see cref="Sessions.SessionType"/> members,
    /// now or later: collectors perform no analysis and the correct per-sim mapping belongs to the
    /// analysis layer, which does not yet do it. Treat this as an uninterpreted sim-specific
    /// integer — comparing it to <see cref="Sessions.SessionType.Race"/> and friends is only valid
    /// once the caller has established which simulator produced the session.
    /// </summary>
    public required SessionType SessionType { get; init; }

    /// <summary>The simulator's own name for the kind of session, for the log.</summary>
    public string? SessionTypeName { get; init; }

    /// <summary>Whether it is the first session of its kind on this server, the second and so on, if known.</summary>
    public int? SessionIteration { get; init; }

    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary><see langword="null"/> while the session is still running.</summary>
    public DateTimeOffset? EndedAtUtc { get; init; }

    /// <summary>
    /// A mutable label, not an identity — players rename themselves. <see cref="SimDriverId"/> is
    /// what ties sessions from the same person together across a rename; this is recorded per
    /// session so the name used at the time is not lost when the person later changes it.
    /// </summary>
    public string? PlayerName { get; init; }

    /// <summary>
    /// The sim's own stable identifier for the player, if known — a durable account id rather
    /// than a display name, so a session can still be attributed to the right person after they
    /// rename themselves. Only unique within the sim that issued it: two sims can hand out the
    /// same numeric id to different people, so consumers must scope it by
    /// <see cref="GameVersion"/>'s game. See <see cref="SimCarId"/> for the same convention
    /// applied to cars.
    /// </summary>
    public string? SimDriverId { get; init; }

    /// <summary>
    /// The simulator's per-session slot for the car this session is collecting, if known.
    /// </summary>
    /// <remarks>
    /// The same fallback join key <see cref="DriverStanding.SlotId"/> is, applied to the local car:
    /// it says which row of a <see cref="SessionStandings"/> roster this machine is the one driving
    /// when <see cref="SimDriverId"/> cannot, which is every offline session on a simulator that
    /// only issues account ids online. Unique within a session and reused across them, so it is a
    /// fallback rather than an identity — see <see cref="DriverStanding.SlotId"/>.
    /// </remarks>
    public int? SimSlotId { get; init; }

    public string? CarName { get; init; }

    public string? CarClassName { get; init; }

    public string? ManufacturerName { get; init; }

    /// <summary>
    /// The sim's own internal identifier for the car driven, if known. Populated even when
    /// <see cref="CarName"/> isn't — some sims (e.g. RaceRoom) expose only numeric car/class/
    /// manufacturer ids over their telemetry API, with no in-process way to resolve them to names.
    /// </summary>
    public string? SimCarId { get; init; }

    /// <summary>The sim's own internal identifier for the car's class, if known. See <see cref="SimCarId"/>.</summary>
    public string? SimCarClassId { get; init; }

    /// <summary>The sim's own internal identifier for the car's manufacturer, if known. See <see cref="SimCarId"/>.</summary>
    public string? SimManufacturerId { get; init; }

    /// <summary>
    /// What this simulator reports about a session that others may not, such as fuel and tyre wear
    /// rates. Shared code passes it on without reading it; the simulator's own storage does.
    /// </summary>
    public JsonElement? Details { get; init; }
}
