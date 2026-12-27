using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared.Bus;

namespace RaceIntelligence.Web.Shared.Publishers;

/// <summary>
/// The collectors that are connected to this hub. What they send goes to the keeper, and the latest of it is kept, so
/// that the keeper can get it again.
/// </summary>
public sealed class LiveCollectors(HubLink keeper, TimeProvider timeProvider)
{
    /// <summary>Held while something is kept and sent, so that a list never says less than what was sent before it.</summary>
    private readonly Lock _gate = new();

    private readonly Dictionary<long, Collector> _connected = [];
    private long _lastConnection;

    /// <summary>A collector has connected.</summary>
    /// <returns>Who it is. The connection has a higher number than every one before it, also than those of other hubs.</returns>
    public LivePublisherIdentity Connect(Guid clientId, string clientName, string clientVersion, Guid? replayId)
    {
        lock (_gate)
        {
            // By the clock, because then a hub that starts, and one that knows nothing of the others, need not ask anybody.
            var now = timeProvider.GetUtcNow();
            _lastConnection = Math.Max(_lastConnection + 1, now.UtcTicks);
            var identity = new LivePublisherIdentity(clientId, clientName, clientVersion, now, replayId, _lastConnection, keeper.HubId);
            _connected[_lastConnection] = new Collector(identity);
            return identity;
        }
    }

    /// <summary>A collector has sent something.</summary>
    public void Say(LivePublisherIdentity identity, LivePublisherMessage message)
    {
        ArgumentNullException.ThrowIfNull(identity);

        lock (_gate)
        {
            var collector = _connected[identity.Connection];
            switch (message)
            {
                case LiveSessionFrame session:
                    if (collector.Session?.RecordingId != session.RecordingId)
                    {
                        collector.Leave();
                    }

                    collector.Session = session;
                    break;
                case LiveStandingsFrame standings when standings.RecordingId == collector.Session?.RecordingId:
                    collector.Standings = standings;
                    collector.StandingsAt = timeProvider.GetTimestamp();
                    break;
                case LiveCarFrame { Rate: LiveRate.Slow } slow when slow.RecordingId == collector.Session?.RecordingId:
                    collector.Slow = slow;
                    break;
                case LiveGoodbye goodbye when goodbye.RecordingId == collector.Session?.RecordingId:
                    collector.Leave();
                    break;
            }

            keeper.Send(new CollectorSays(identity, message));
        }
    }

    /// <summary>The connection of a collector has ended.</summary>
    public void Disconnect(LivePublisherIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        lock (_gate)
        {
            _connected.Remove(identity.Connection);
            keeper.Send(new CollectorLeft(identity));
        }
    }

    /// <summary>Tells the keeper about all of them, also when there are none.</summary>
    public void SendList()
    {
        lock (_gate)
        {
            keeper.Send(new ConnectedCollectors([
                .. _connected.Values.Where(collector => collector.Session is not null).Select(collector => new ConnectedCollector(
                    collector.Identity,
                    collector.Session!,
                    collector.Standings,
                    timeProvider.GetElapsedTime(collector.StandingsAt),
                    collector.Slow)),
            ]));
        }
    }

    private sealed class Collector(LivePublisherIdentity identity)
    {
        public LivePublisherIdentity Identity { get; } = identity;

        public LiveSessionFrame? Session { get; set; }

        public LiveStandingsFrame? Standings { get; set; }

        public long StandingsAt { get; set; }

        public LiveCarFrame? Slow { get; set; }

        public void Leave() => (Session, Standings, Slow) = (null, null, null);
    }
}
