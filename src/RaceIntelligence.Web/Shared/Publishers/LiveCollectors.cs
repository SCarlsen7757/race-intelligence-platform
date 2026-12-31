using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared.Bus;

namespace RaceIntelligence.Web.Shared.Publishers;

/// <summary>
/// The collectors that are connected to this hub. What they send goes to the keeper, and the latest of it is kept, so
/// that the keeper can get it again.
/// </summary>
public sealed class LiveCollectors(HubLink keeper, ConnectionNumbers numbers, TimeProvider timeProvider)
{
    /// <summary>Held while something is kept and sent, so that a list never says less than what was sent before it.</summary>
    private readonly Lock _gate = new();

    private readonly Dictionary<long, Collector> _connected = [];

    /// <summary>A collector has connected.</summary>
    /// <returns>Who it is.</returns>
    public LivePublisherIdentity Connect(Guid clientId, string clientName, string clientVersion, Guid? replayId)
    {
        lock (_gate)
        {
            var identity = new LivePublisherIdentity(
                clientId, clientName, clientVersion, timeProvider.GetUtcNow(), replayId, numbers.Next(), keeper.HubId);
            _connected[identity.Connection] = new Collector(identity);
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

            var number = keeper.Send(new CollectorSays(identity, message));
            if (ReferenceEquals(message, collector.Standings))
            {
                collector.StandingsNumber = number;
            }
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
                    collector.StandingsNumber,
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

        public long StandingsNumber { get; set; }

        public LiveCarFrame? Slow { get; set; }

        public void Leave() => (Session, Standings, Slow) = (null, null, null);
    }
}
