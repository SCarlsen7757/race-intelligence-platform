using MessagePack;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared.Bus;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// Takes in what the hubs send, and passes it on to the rooms. There is one keeper, however many hubs there are.
/// </summary>
public sealed class LiveKeeper : IDisposable
{
    /// <summary>A hub that has been silent for so long is gone, and its collectors with it.</summary>
    private static readonly TimeSpan HubGoneAfter = HubReports.Interval * 3;

    private readonly LiveRoomRegistry _rooms;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LiveKeeper> _logger;

    /// <summary>Held while the hubs are looked at, and taken before the lock of the rooms.</summary>
    private readonly Lock _gate = new();

    private readonly Dictionary<Guid, Hub> _hubs = [];
    private readonly IDisposable _listening;
    private bool _hasEnded;

    /// <summary>Begins to listen to the hubs.</summary>
    public LiveKeeper(LiveRoomRegistry rooms, ILiveBus bus, TimeProvider timeProvider, ILogger<LiveKeeper> logger)
    {
        ArgumentNullException.ThrowIfNull(bus);

        _rooms = rooms;
        _timeProvider = timeProvider;
        _logger = logger;
        _listening = bus.ListenAsKeeper(Receive);
    }

    /// <summary>Stops listening, because another hub is the keeper from now on. Nothing changes the rooms after this.</summary>
    public void Dispose()
    {
        _listening.Dispose();
        lock (_gate)
        {
            _hasEnded = true;
        }
    }

    /// <summary>Removes the collectors of hubs that are gone, and the rooms that have ended.</summary>
    public void Sweep()
    {
        lock (_gate)
        {
            foreach (var (hubId, hub) in _hubs)
            {
                if (!hub.IsGone && _timeProvider.GetElapsedTime(hub.HeardAt) > HubGoneAfter)
                {
                    _logger.LogWarning("Hub {HubId} has been silent for {Seconds:0} seconds. Its collectors are gone.", hubId, HubGoneAfter.TotalSeconds);
                    hub.IsGone = true;
                    _rooms.TakeList(hubId, []);
                }
            }

            _rooms.RemoveExpiredRooms();
        }
    }

    private void Receive(ReadOnlyMemory<byte> bytes)
    {
        lock (_gate)
        {
            // It was on its way already.
            if (_hasEnded)
            {
                return;
            }

            try
            {
                Take(MessagePackSerializer.Deserialize<HubEnvelope>(bytes.Span, LiveMessagePackOptions.Default));
            }
            catch (Exception ex)
            {
                // It is one message of one collector, and must not end live for everybody.
                _logger.LogError(ex, "A message of a hub could not be taken in. It is left out.");
            }
        }
    }

    private void Take(HubEnvelope envelope)
    {
        if (!_hubs.TryGetValue(envelope.HubId, out var hub))
        {
            _hubs[envelope.HubId] = hub = new Hub();
        }
        else if (envelope.Number <= hub.Number)
        {
            // Late, or a second time.
            return;
        }

        hub.Number = envelope.Number;
        hub.HeardAt = _timeProvider.GetTimestamp();
        hub.IsGone = false;
        switch (envelope.Message)
        {
            case CollectorSays { Collector: var collector, Message: LiveSessionFrame session }:
                _rooms.Announce(collector, session);
                break;
            case CollectorSays { Collector: var collector, Message: LiveStandingsFrame standings }:
                _rooms.ApplyStandings(collector, standings, envelope.Number);
                break;
            case CollectorSays { Collector: var collector, Message: LiveCarFrame car }:
                _rooms.ApplyCar(collector, car);
                break;
            case CollectorSays { Collector: var collector, Message: LiveGoodbye goodbye }:
                _rooms.LeaveSession(collector, goodbye.RecordingId);
                break;
            case CollectorLeft { Collector: var collector }:
                _rooms.RemovePublisher(collector);
                break;
            case ConnectedCollectors { Collectors: var collectors }:
                _rooms.TakeList(envelope.HubId, collectors);
                break;
            case HubQuestion { Everything: true } question:
                _rooms.SendEverything(new AnsweredQuestion(envelope.HubId, question.Question));
                break;
            case HubQuestion question:
                _rooms.SendRooms(new AnsweredQuestion(envelope.HubId, question.Question));
                break;
        }
    }

    private sealed class Hub
    {
        public long Number { get; set; }

        public long HeardAt { get; set; }

        /// <summary>It has been silent for too long. Its number is still known, for what comes late.</summary>
        public bool IsGone { get; set; }
    }
}
