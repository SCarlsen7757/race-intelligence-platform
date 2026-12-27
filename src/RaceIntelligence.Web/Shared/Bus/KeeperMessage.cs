using System.Text.Json.Serialization;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>What the keeper tells every hub. In JSON, as what viewers get.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(LiveRooms), "rooms")]
[JsonDerivedType(typeof(ForViewers), "forViewers")]
[JsonDerivedType(typeof(Everything), "everything")]
public abstract record KeeperMessage;

/// <summary>Which rooms there are. One that is not in it has gone.</summary>
/// <param name="All">All of them, the last updated first.</param>
/// <param name="Hidden">Those that are not on the list for viewers yet.</param>
/// <param name="MovedTo">Which room others have become part of.</param>
/// <param name="HighestConnection">The highest number that any connection of a collector has had.</param>
/// <param name="Changed">
/// All of the room that somebody came to or left, because that changes more than what viewers are told. In the same
/// message, so that whoever is sent on to it finds the drivers there.
/// </param>
/// <param name="Answers">The question of a hub that this answers, if any.</param>
public sealed record LiveRooms(
    IReadOnlyList<LiveRoomSummary> All,
    IReadOnlyList<string> Hidden,
    IReadOnlyDictionary<string, string> MovedTo,
    long HighestConnection,
    RoomContents? Changed = null,
    AnsweredQuestion? Answers = null) : KeeperMessage;

/// <summary>A question that the keeper answers. What the hub had not heard of when it asked, it has heard of now.</summary>
public sealed record AnsweredQuestion(Guid HubId, long Question);

/// <summary>All that a hub has to know about one room.</summary>
/// <param name="SessionState">The state of the session.</param>
/// <param name="Tower">The timing, or null while nobody sends it.</param>
/// <param name="WithTelemetry">The drivers whose own collector is connected.</param>
/// <param name="Laps">The laps of every driver that the room has seen, also of those without any.</param>
/// <param name="Slow">The latest slow telemetry of each driver that has it.</param>
public sealed record RoomContents(
    SessionStateMessage SessionState,
    TowerSnapshotMessage? Tower,
    IReadOnlyList<string> WithTelemetry,
    IReadOnlyList<LapHistoryMessage> Laps,
    IReadOnlyList<CarFrameMessage> Slow);

/// <summary>Something that has changed in a room, for those who watch it.</summary>
public sealed record ForViewers(LiveViewMessage Message) : KeeperMessage;

/// <summary>All rooms with their contents, for a hub that has no copy or missed something.</summary>
public sealed record Everything(LiveRooms Rooms, IReadOnlyList<RoomContents> Contents) : KeeperMessage;

/// <summary>A message and its place among the others.</summary>
/// <param name="Keeper">Another number for each keeper, and a higher one for each that takes over.</param>
/// <param name="Number">Goes up by one with each message, so that a hub sees when it missed one.</param>
/// <param name="Message">What it says.</param>
public sealed record KeeperEnvelope(long Keeper, long Number, KeeperMessage Message);
