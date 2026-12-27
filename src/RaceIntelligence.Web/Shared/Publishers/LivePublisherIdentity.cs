using MessagePack;

namespace RaceIntelligence.Web.Shared.Publishers;

/// <summary>Who a publisher is, fixed for the life of its connection.</summary>
/// <param name="ClientId">Stable per installation, so a reconnect is recognised as the same publisher.</param>
/// <param name="ClientName">The human-readable label shown in the dashboard's client list.</param>
/// <param name="ClientVersion">The collector's version, for diagnosing a mixed-version fleet.</param>
/// <param name="ConnectedAtUtc">Server time the connection was established.</param>
/// <param name="ReplayId">Which replay it sends, or null for a session being driven now.</param>
/// <param name="Connection">Another number for each connection. The highest of one collector is the newest, whichever hub it is to.</param>
/// <param name="HubId">The hub that it is connected to.</param>
[MessagePackObject]
public sealed record LivePublisherIdentity(
    [property: Key(0)] Guid ClientId,
    [property: Key(1)] string ClientName,
    [property: Key(2)] string ClientVersion,
    [property: Key(3)] DateTimeOffset ConnectedAtUtc,
    [property: Key(4)] Guid? ReplayId,
    [property: Key(5)] long Connection,
    [property: Key(6)] Guid HubId);
