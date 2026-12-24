using System.Text.Json.Serialization;
using MessagePack;

namespace RaceIntelligence.Live.Contracts.Publish;

/// <summary>
/// Base type for every message a collector sends to the live hub over its publishing WebSocket.
/// </summary>
/// <remarks>
/// <para>
/// A MessagePack union rather than an envelope with a hand-rolled type tag: the union key is
/// written by the serializer and dispatched by it on the way back, so a new message type cannot be
/// added without also being decodable, and there is no switch to forget to update.
/// </para>
/// <para>
/// <b>Union keys are not permanent yet.</b> Before the first release tag there is no deployed
/// client for a renumbering to break — hub and collector are built from one commit — so a message
/// type may be added, removed or renumbered as the shape demands, and
/// <see cref="LiveSchemaVersion"/> stays at 1 through all of it.
/// </para>
/// <para>
/// From <c>v1.0.0</c> that inverts and keys become permanent: reusing one for a different type
/// would make a deployed client's frames decode as the wrong message rather than failing cleanly,
/// so new types would take the next free key and retired ones would leave theirs vacant forever.
/// </para>
/// </remarks>
[MessagePackObject]
[UnionTag(typeof(LiveHello), 0)]
[UnionTag(typeof(LiveSessionFrame), 1)]
[UnionTag(typeof(LiveStandingsFrame), 2)]
[UnionTag(typeof(LiveCarFrame), 3)]
[UnionTag(typeof(LiveGoodbye), 4)]
public abstract record LivePublisherMessage;

/// <summary>
/// The first message on a publishing connection: who is connecting and what they can produce.
/// </summary>
/// <remarks>
/// The hub rejects a connection whose <see cref="SchemaVersion"/> it does not support, and
/// otherwise holds this for the lifetime of the socket — nothing here changes while connected, so
/// no later message repeats it.
/// </remarks>
/// <param name="SchemaVersion">The wire schema this client was written against. See <see cref="LiveSchemaVersion"/>.</param>
/// <param name="ClientId">
/// Stable per installation, not per connection. It is what lets a reconnecting client be
/// recognised as the same publisher rather than appearing as a second one alongside its own stale
/// entry.
/// </param>
/// <param name="ClientName">A human-readable label for the machine or driver, shown in the dashboard's client list.</param>
/// <param name="ClientVersion">The collector's assembly version, for diagnosing a mixed-version fleet.</param>
/// <param name="GameKey">Which simulator this client is collecting from (e.g. <c>raceroom</c>).</param>
/// <param name="Capabilities">
/// The connector's <see cref="RaceIntelligence.Core.Capabilities.SimCapabilities"/> bitmask. The
/// dashboard renders panels from this rather than branching on <paramref name="GameKey"/>.
/// </param>
/// <param name="ReplayId">
/// Which replay of a stored session this is, or null for a session being driven now. Only a replay
/// service's key may give one, and it must.
/// </param>
[MessagePackObject]
public sealed record LiveHello(
    [property: Key(0)] int SchemaVersion,
    [property: Key(1)] Guid ClientId,
    [property: Key(2)] string ClientName,
    [property: Key(3)] string ClientVersion,
    [property: Key(4)] string GameKey,
    [property: Key(5)] ulong Capabilities,
    [property: Key(6)] Guid? ReplayId = null) : LivePublisherMessage;

/// <summary>
/// Announces the session this client is now publishing, and the room it believes it belongs to.
/// </summary>
/// <remarks>
/// Sent when a session starts and whenever the roster changes enough to move the fingerprint. The
/// hub uses <paramref name="TrackName"/>, <paramref name="LayoutName"/>,
/// <paramref name="SessionType"/> and <paramref name="SessionIteration"/> — the same tuple the
/// RaceRoom connector already uses to identify a session — plus <paramref name="GameKey"/> as a
/// room key, then confirms it against <paramref name="RosterFingerprint"/> before merging two
/// clients. The key alone is not enough: two people qualifying at the same track at the same time
/// in different servers produce identical keys and completely different rosters.
/// </remarks>
/// <param name="SessionId">The publishing client's own id for this session. Not shared between clients.</param>
/// <param name="GameKey">Which simulator produced it.</param>
/// <param name="TrackName">Track name as the simulator reports it.</param>
/// <param name="LayoutName">Layout name as the simulator reports it.</param>
/// <param name="LayoutLengthMeters">Lap length, when reported.</param>
/// <param name="SessionType">
/// <b>The simulator's own raw session type value, uninterpreted.</b> It arrives here typed as
/// <see cref="RaceIntelligence.Core.Sessions.SessionType"/>, but the connector deliberately does
/// not translate RaceRoom's numbering into the canonical enum's — see the remarks on
/// <c>R3ETelemetryMapper.ToSessionInfo</c>. The enum is a carrier for the raw int, not a
/// conversion of it, so RaceRoom's 0 is practice while the canonical 0 is unknown.
/// <para>
/// Anything rendering this therefore has to interpret it against <paramref name="GameKey"/>.
/// Reading it as canonical shifts every label by one, which looks entirely plausible on screen —
/// a race reported as qualifying — and is why this is spelled out rather than left to the type.
/// </para>
/// </param>
/// <param name="SessionIteration">Which session of this type it is (first qualifying, second, ...).</param>
/// <param name="StartedAtUtc">When the client observed the session start.</param>
/// <param name="PlayerName">The local driver's display name.</param>
/// <param name="LocalSimDriverId">
/// The local driver's simulator identity, when known. This is the key by which this client's rich
/// telemetry is attached to the right row of a merged timing tower.
/// </param>
/// <param name="LocalSlotId">
/// The local car's per-session slot, when known — the fallback for attaching this client's rich
/// telemetry to a tower row when <paramref name="LocalSimDriverId"/> is absent.
/// <para>
/// It is absent for a whole class of session rather than rarely: RaceRoom issues account ids only
/// to authenticated online sessions and reports 0 or -1 offline, so an offline or single-player
/// race has no local identity at all. Without this the car frames resolve to no
/// tower row and are dropped, and the driver's own car shows no pedals, no tyre data and no
/// damage while the timing tower — which falls back to <c>slot:</c> keys of its own — carries on
/// looking healthy.
/// </para>
/// </param>
/// <param name="RosterFingerprint">
/// A stable hash of the sorted driver identities this client can see. Two clients in the same
/// server produce the same fingerprint; a key collision between different servers does not.
/// </param>
/// <param name="RosterSize">How many cars went into <paramref name="RosterFingerprint"/>, so the hub can weigh a partial overlap.</param>
[MessagePackObject]
public sealed record LiveSessionFrame(
    [property: Key(0)] Guid SessionId,
    [property: Key(1)] string GameKey,
    [property: Key(2)] string TrackName,
    [property: Key(3)] string LayoutName,
    [property: Key(4)] float? LayoutLengthMeters,
    [property: Key(5)] int SessionType,
    [property: Key(6)] int SessionIteration,
    [property: Key(7)] DateTimeOffset StartedAtUtc,
    [property: Key(8)] string? PlayerName,
    [property: Key(9)] string? LocalSimDriverId,
    [property: Key(10)] string RosterFingerprint,
    [property: Key(11)] int RosterSize,
    [property: Key(12)] int? LocalSlotId) : LivePublisherMessage;

/// <summary>
/// A snapshot of every car this client can see — the observed, scoring-granularity view.
/// </summary>
/// <param name="SessionId">The publishing client's session id.</param>
/// <param name="CapturedAtUtc">
/// When the client captured it. Useful for reporting a client's own latency, but never for
/// ordering one client's frames against another's — two gaming PCs have two unsynchronised
/// clocks, so the hub orders across publishers by arrival instead.
/// </param>
/// <param name="SimulationTime">The simulator's clock at capture, which does order one client's frames reliably.</param>
/// <param name="LocalSimDriverId">Which row of <paramref name="Drivers"/> this client has rich telemetry for.</param>
/// <param name="Drivers">Every car in the session, in the simulator's own order.</param>
/// <param name="PitWindow">
/// The session's mandatory pit window, or <see langword="null"/> from a connector that does not
/// report one. Rides the standings frame rather than the session announcement because its status
/// changes as the race runs, and this is the message that repeats.
/// </param>
[MessagePackObject]
public sealed record LiveStandingsFrame(
    [property: Key(0)] Guid SessionId,
    [property: Key(1)] DateTimeOffset CapturedAtUtc,
    [property: Key(2)] double? SimulationTime,
    [property: Key(3)] string? LocalSimDriverId,
    [property: Key(4)] IReadOnlyList<LiveDriverDto> Drivers,
    [property: Key(5)] LivePitWindowDto? PitWindow = null,
    [property: Key(6)] LiveRaceLengthDto? RaceLength = null,
    [property: Key(7)] IReadOnlyList<LiveTrackSectorDto>? Sectors = null) : LivePublisherMessage;

/// <summary>One sector of the track, on the wire. See <see cref="RaceIntelligence.Core.Sessions.TrackSector"/>.</summary>
[MessagePackObject]
public sealed record LiveTrackSectorDto(
    [property: Key(0)] float? Start,
    [property: Key(1)] bool? Yellow);

/// <summary>The session's mandatory pit window, on the wire.</summary>
/// <remarks>
/// <see cref="Status"/> and <see cref="Unit"/> travel as plain <see cref="int"/> for the same reason
/// <see cref="LiveDriverDto.PitLaneState"/> does: the value comes from another machine's build, which
/// may know a code this one does not, and an unrecognised code has to degrade to "unavailable"
/// rather than land in an enum as an out-of-range value every downstream <c>switch</c> falls through.
/// </remarks>
/// <param name="Status">As <see cref="RaceIntelligence.Core.Sessions.PitWindowStatus"/>.</param>
/// <param name="Start">Where the window opens, in <paramref name="Unit"/>; null when unreported.</param>
/// <param name="End">Where the window closes, in <paramref name="Unit"/>; null when unreported.</param>
/// <param name="Unit">As <see cref="RaceIntelligence.Core.Sessions.PitWindowUnit"/>.</param>
[MessagePackObject]
public sealed record LivePitWindowDto(
    [property: Key(0)] int Status,
    [property: Key(1)] int? Start,
    [property: Key(2)] int? End,
    [property: Key(3)] int Unit);

/// <summary>How long the race is, on the wire.</summary>
/// <remarks>
/// <see cref="Unit"/> travels as a plain <see cref="int"/> for the reason
/// <see cref="LivePitWindowDto"/> gives: the value comes from another machine's build, and an
/// unrecognised code must degrade to "unknown" rather than land in an enum out of range.
/// <para>
/// Both figures ride together and neither is inferred from the other. A simulator may report a lap
/// count in a timed session or a duration in a lap race, and only <see cref="Unit"/> says which one
/// actually ends the race.
/// </para>
/// </remarks>
/// <param name="Laps">Total laps; null when the session is not run to a lap count.</param>
/// <param name="DurationSeconds">Total session length in seconds; null when not run to a clock.</param>
/// <param name="Unit">As <see cref="RaceIntelligence.Core.Sessions.RaceLengthUnit"/>.</param>
[MessagePackObject]
public sealed record LiveRaceLengthDto(
    [property: Key(0)] int? Laps,
    [property: Key(1)] double? DurationSeconds,
    [property: Key(2)] int Unit);

/// <summary>
/// How often a car frame of this kind is sent, and so how long a newer one takes to replace it.
/// </summary>
/// <remarks>
/// The hub conflates per rate, which is all it needs to know about a frame's content: a fast frame
/// must never take the place of a slow one still waiting, because the slow one is not repeated for
/// another second. What belongs at which rate is the simulator's decision.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<LiveRate>))]
public enum LiveRate
{
    /// <summary>Every poll. For what is read a corner at a time.</summary>
    Fast = 0,

    /// <summary>About once a second. For what is read over a stint.</summary>
    Medium = 1,

    /// <summary>About once a second, and last in line. For what rarely changes.</summary>
    Slow = 2,
}

/// <summary>
/// The local car's own telemetry, in whatever shape its simulator reports it.
/// </summary>
/// <remarks>
/// The hub checks that <paramref name="Payload"/> is a JSON object and passes it on unread. No
/// channel is named here because no channel is common to every simulator, not even speed, and a
/// required field one of them lacks would have to be filled with an invented value.
/// </remarks>
/// <param name="SessionId">The session these values belong to.</param>
/// <param name="SimDriverId">Whose car it is, or <see langword="null"/> when the simulator does not say.</param>
/// <param name="CapturedAtUtc">When the simulator was read, on the publishing machine's clock.</param>
/// <param name="Rate">Which of the car's three streams this is.</param>
/// <param name="Payload">A UTF-8 JSON object that only the simulator's own collector and frontend understand.</param>
[MessagePackObject]
public sealed record LiveCarFrame(
    [property: Key(0)] Guid SessionId,
    [property: Key(1)] string? SimDriverId,
    [property: Key(2)] DateTimeOffset CapturedAtUtc,
    [property: Key(3)] LiveRate Rate,
    [property: Key(4)] ReadOnlyMemory<byte> Payload) : LivePublisherMessage;

/// <summary>Sent when a client stops publishing a session cleanly, so the hub need not wait for a timeout.</summary>
/// <param name="SessionId">The session being closed.</param>
/// <param name="Reason">A short human-readable explanation, shown in the dashboard's client list.</param>
[MessagePackObject]
public sealed record LiveGoodbye(
    [property: Key(0)] Guid SessionId,
    [property: Key(1)] string? Reason) : LivePublisherMessage;
