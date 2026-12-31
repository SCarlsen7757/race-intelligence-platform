using MessagePack;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared.Publishers;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>What a hub tells the keeper. In MessagePack, as what collectors send.</summary>
[MessagePackObject]
[UnionTag(typeof(CollectorSays), 0)]
[UnionTag(typeof(CollectorLeft), 1)]
[UnionTag(typeof(ConnectedCollectors), 2)]
[UnionTag(typeof(HubQuestion), 3)]
public abstract record HubMessage;

/// <summary>A collector sent this.</summary>
[MessagePackObject]
public sealed record CollectorSays(
    [property: Key(0)] LivePublisherIdentity Collector,
    [property: Key(1)] LivePublisherMessage Message) : HubMessage;

/// <summary>The connection of a collector has ended.</summary>
[MessagePackObject]
public sealed record CollectorLeft([property: Key(0)] LivePublisherIdentity Collector) : HubMessage;

/// <summary>
/// All collectors that are connected to this hub and in a session. It is sent again and again, and so repairs what got lost.
/// </summary>
[MessagePackObject]
public sealed record ConnectedCollectors([property: Key(0)] IReadOnlyList<ConnectedCollector> Collectors) : HubMessage;

/// <summary>One collector and the latest that it sent.</summary>
/// <param name="Collector">Who it is.</param>
/// <param name="Session">The session that it is in.</param>
/// <param name="Standings">Its latest timing, or null before the first.</param>
/// <param name="StandingsAge">How long ago that came. An age, because the keeper's clock may be another one.</param>
/// <param name="StandingsNumber">The number of the message that it came with, so that the keeper sees whether that got lost.</param>
/// <param name="Slow">Its latest slow telemetry, or null before the first.</param>
[MessagePackObject]
public sealed record ConnectedCollector(
    [property: Key(0)] LivePublisherIdentity Collector,
    [property: Key(1)] LiveSessionFrame Session,
    [property: Key(2)] LiveStandingsFrame? Standings,
    [property: Key(3)] TimeSpan StandingsAge,
    [property: Key(4)] long StandingsNumber,
    [property: Key(5)] LiveCarFrame? Slow);

/// <summary>
/// A viewer asks for something that this hub doesn't know, or this hub missed something. The keeper answers with
/// <see cref="LiveRooms"/> or <see cref="Bus.Everything"/>, and says which question it answers.
/// </summary>
/// <param name="Question">Its number.</param>
/// <param name="Everything">Whether the hub needs all there is, and not only what it has not heard of yet.</param>
[MessagePackObject]
public sealed record HubQuestion(
    [property: Key(0)] long Question,
    [property: Key(1)] bool Everything) : HubMessage;

/// <summary>A message and where it came from.</summary>
/// <param name="HubId">The hub that sent it. A hub that starts again has another one.</param>
/// <param name="Number">Goes up with each message of the hub, so that the keeper can leave out what comes late or twice.</param>
/// <param name="Message">What it says.</param>
[MessagePackObject]
public sealed record HubEnvelope(
    [property: Key(0)] Guid HubId,
    [property: Key(1)] long Number,
    [property: Key(2)] HubMessage Message);
