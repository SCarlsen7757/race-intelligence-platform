using System.Text.Json;

namespace RaceIntelligence.Ingest.Contracts;

/// <summary>
/// Request body for <c>POST /api/v1/recordings</c>: registers what a collector starts to record of a session, or
/// confirms an already-registered one.
/// </summary>
/// <remarks>
/// Idempotent on <see cref="RecordingId"/>: the collector assigns the id itself (it must be
/// known before the first telemetry sample can reference it), so a retried create after a dropped
/// response must return success rather than a duplicate-key error. See the API's recording endpoint
/// for how that idempotency is implemented.
/// </remarks>
/// <param name="SchemaVersion">The wire schema version this body was written against. See <see cref="SchemaVersion"/>.</param>
/// <param name="RecordingId">Unique identifier for this recording, assigned by the collector. Also referenced by every lap and telemetry sample of it.</param>
/// <param name="GameVersion">The exact simulator build, telemetry API version, and connector version that will produce this session's data.</param>
/// <param name="Capabilities">The <see cref="RaceIntelligence.Core.Capabilities.SimCapabilities"/> flag set available from this session's source, as its raw bit pattern.</param>
/// <param name="TrackName">Name of the track.</param>
/// <param name="LayoutName">Name of the specific layout/configuration of the track used.</param>
/// <param name="LayoutLengthMeters">Length of the layout, in meters, if known.</param>
/// <param name="SessionType">The kind of session, as the sim's raw session-type value reinterpreted through <see cref="RaceIntelligence.Core.Sessions.SessionType"/>'s underlying type — collectors don't translate it to the enum's named values, since the correct mapping depends on which sim produced it.</param>
/// <param name="SessionIteration">Whether it is the first session of its type on this server, the second and so on, if known.</param>
/// <param name="StartedAtUtc">UTC time the session started.</param>
/// <param name="PlayerName">Name of the player/driver, if known.</param>
/// <param name="CarName">Name of the car driven, if known.</param>
/// <param name="CarClassName">Name of the car's class, if known.</param>
/// <param name="ManufacturerName">Name of the car's manufacturer, if known.</param>
/// <param name="SimCarId">The sim's own internal identifier for the car driven, if known — populated even when <paramref name="CarName"/> isn't, for sims that expose only numeric ids.</param>
/// <param name="SimCarClassId">The sim's own internal identifier for the car's class, if known. See <paramref name="SimCarId"/>.</param>
/// <param name="SimManufacturerId">The sim's own internal identifier for the car's manufacturer, if known. See <paramref name="SimCarId"/>.</param>
/// <param name="Details">What this simulator reports about a session that others may not. The endpoint passes it to the simulator's storage without reading it.</param>
/// <param name="SimDriverId">The sim's own stable identifier for the player, if known — a durable account id rather than a display name, so a session still resolves to the right driver after they rename themselves. Only unique within the sim that issued it, so consumers must scope it by <paramref name="GameVersion"/>'s game. See <paramref name="SimCarId"/> for the same convention applied to cars.</param>
public sealed record RecordingCreateRequest(
    int SchemaVersion,
    Guid RecordingId,
    GameVersionDto GameVersion,
    ulong Capabilities,
    string TrackName,
    string LayoutName,
    float? LayoutLengthMeters,
    int SessionType,
    int? SessionIteration,
    DateTimeOffset StartedAtUtc,
    string? PlayerName,
    string? CarName,
    string? CarClassName,
    string? ManufacturerName,
    JsonElement? Details,
    string? SimCarId = null,
    string? SimCarClassId = null,
    string? SimManufacturerId = null,
    string? SimDriverId = null);
