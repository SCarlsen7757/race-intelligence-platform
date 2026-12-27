using MessagePack;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared.Publishers;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>What a hub tells the keeper. In MessagePack, as what collectors send.</summary>
[MessagePackObject]
[UnionTag(typeof(CollectorSays), 0)]
[UnionTag(typeof(CollectorLeft), 1)]
[UnionTag(typeof(ConnectedCollectors), 2)]
[UnionTag(typeof(NeedsEverything), 3)]
[UnionTag(typeof(NeedsRooms), 4)]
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
/// <param name="Slow">Its latest slow telemetry, or null before the first.</param>
[MessagePackObject]
public sealed record ConnectedCollector(
    [property: Key(0)] LivePublisherIdentity Collector,
    [property: Key(1)] LiveSessionFrame Session,
    [property: Key(2)] LiveStandingsFrame? Standings,
    [property: Key(3)] TimeSpan StandingsAge,
    [property: Key(4)] LiveCarFrame? Slow);

/// <summary>This hub has no copy of the races, or missed something. The keeper answers with <see cref="Everything"/>.</summary>
[MessagePackObject]
public sealed record NeedsEverything : HubMessage;

/// <summary>Somebody wants to watch a room that this hub doesn't know. The keeper answers with <see cref="LiveRooms"/>.</summary>
[MessagePackObject]
public sealed record NeedsRooms : HubMessage;

/// <summary>A message and where it came from.</summary>
/// <param name="HubId">The hub that sent it. A hub that starts again has another one.</param>
/// <param name="Number">Goes up with each message of the hub, so that the keeper can leave out what comes late or twice.</param>
/// <param name="Message">What it says.</param>
[MessagePackObject]
public sealed record HubEnvelope(
    [property: Key(0)] Guid HubId,
    [property: Key(1)] long Number,
    [property: Key(2)] HubMessage Message);
