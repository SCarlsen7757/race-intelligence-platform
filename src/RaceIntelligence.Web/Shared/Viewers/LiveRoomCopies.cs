using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Bus;

namespace RaceIntelligence.Web.Shared.Viewers;

/// <summary>
/// This hub's copy of every live race. Viewers are answered from it, and get what the keeper sends when it changes.
/// </summary>
/// <remarks>
/// It only repeats what the keeper says. When a message is missing, the copy stays as it is until it can be replaced by a
/// whole one, and before the first one viewers wait. Nobody is told that a session is gone because this hub doesn't know.
/// </remarks>
public sealed class LiveRoomCopies
{
    private readonly LiveViewerRegistry _viewers;
    private readonly ILogger<LiveRoomCopies> _logger;

    /// <summary>
    /// Held while a message is taken in and passed on, and while a viewer begins to watch something. So a viewer gets
    /// everything that comes after what it was answered. A viewer's own lock comes after this one.
    /// </summary>
    private readonly Lock _gate = new();

    private readonly Dictionary<string, RoomCopy> _rooms = [with(StringComparer.Ordinal)];
    private IReadOnlyDictionary<string, string> _movedTo = new Dictionary<string, string>();
    private RoomListMessage? _list;

    private long _keeper;
    private long _number;
    private TaskCompletionSource _hole = CompletedHole();

    /// <summary>Begins to listen to the keeper.</summary>
    public LiveRoomCopies(LiveViewerRegistry viewers, ILiveBus bus, ILogger<LiveRoomCopies> logger)
    {
        ArgumentNullException.ThrowIfNull(bus);

        _viewers = viewers;
        _logger = logger;
        bus.ListenAsHub(Receive);
    }

    /// <summary>Whether this is all there is. If not, the keeper has to be asked for everything.</summary>
    public bool IsComplete => !Hole.IsCompleted;

    /// <summary>Ends when a message is missing.</summary>
    public Task Hole
    {
        get
        {
            lock (_gate)
            {
                return _hole.Task;
            }
        }
    }

    /// <summary>The sessions that viewers can choose from, or null while this hub doesn't know them yet.</summary>
    public RoomListMessage? List
    {
        get
        {
            lock (_gate)
            {
                return _list;
            }
        }
    }

    /// <summary>Registers a newly connected viewer and sends it the list, which is what it shows first.</summary>
    public void Add(LiveViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);

        lock (_gate)
        {
            _viewers.Add(viewer);
            if (_list is { } list)
            {
                viewer.Queue.OfferRoomList(list);
            }
        }
    }

    /// <summary>Lets a viewer watch a room, and answers with all that is known of it.</summary>
    public void Watch(LiveViewer viewer, string roomId)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(roomId);

        lock (_gate)
        {
            if (_rooms.TryGetValue(roomId, out var room))
            {
                viewer.WatchRoom(roomId);

                // Before the tower, and always. A change is only sent when something changes, so whoever comes ten minutes
                // after the pit window opened would never hear of it.
                viewer.OfferSessionState(room.SessionState);
                if (room.Tower is { } tower)
                {
                    viewer.OfferTower(tower);
                }
            }
            else if (_movedTo.TryGetValue(roomId, out var movedTo))
            {
                viewer.SendOn(roomId, movedTo);
            }
            else if (!IsComplete)
            {
                // Answered when the copy is whole.
                viewer.WatchRoom(roomId);
            }
            else
            {
                viewer.Queue.OfferError(Unknown(roomId));
            }
        }
    }

    /// <summary>Lets a viewer follow a driver at full rate.</summary>
    public void Focus(LiveViewer viewer, string driverKey)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_gate)
        {
            if (!IsWatching(viewer, "Pick a session before following a driver in it.", out var room))
            {
                return;
            }

            // Answered explicitly rather than by silence. A driver with no client running looks
            // identical in the tower to one whose telemetry simply has not arrived yet, and a viewer
            // that clicked a row deserves to be told which it is instead of watching an empty panel.
            if (IsComplete && room?.Knows(driverKey) is false)
            {
                viewer.Queue.OfferError(UnknownDriver());
                return;
            }

            // Also without a collector. It may be on its way back, after the same hiccup as this viewer, and nobody
            // asks again when it is.
            viewer.Focus(driverKey, room?.Slow.GetValueOrDefault(driverKey));
            if (room?.WithTelemetry.Contains(driverKey) is false)
            {
                viewer.Queue.OfferError(new LiveErrorMessage(
                    LiveErrorCodes.NoTelemetryForDriver,
                    "That driver is not running a collector, so only timing is available for them.", driverKey));
            }
        }
    }

    /// <summary>Subscribes a viewer to one driver's completed laps, and answers with those that are known.</summary>
    /// <remarks>
    /// Also for a driver without a collector. The laps are read out of the timing, which describes every car.
    /// </remarks>
    public void SubscribeLapHistory(LiveViewer viewer, string driverKey)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_gate)
        {
            if (!IsWatching(viewer, "Pick a session before following a driver's laps in it.", out var room))
            {
                return;
            }

            if (IsComplete && room?.Knows(driverKey) is false)
            {
                viewer.Queue.OfferError(UnknownDriver());
                return;
            }

            viewer.SubscribeLapHistory(driverKey);

            // Sent straight away rather than waiting for the driver's next lap, which on a long circuit
            // is minutes of an empty panel — and would be forever for a driver who has finished.
            if (room is not null)
            {
                viewer.OfferLapHistory(room.Laps.GetValueOrDefault(driverKey)
                    ?? new LapHistoryMessage(room.SessionState.RoomId, driverKey, [], Truncated: false));
            }
        }
    }

    /// <summary>
    /// Whether a viewer watches a room. When it doesn't it is told so, but not while it is on its way to the room that the
    /// last one became part of.
    /// </summary>
    /// <param name="viewer">Who asks.</param>
    /// <param name="pickFirst">What to say to one that has not chosen a room.</param>
    /// <param name="room">The room, or null while there is no copy of it yet.</param>
    private bool IsWatching(LiveViewer viewer, string pickFirst, out RoomCopy? room)
    {
        room = null;
        if (viewer.RoomId is not { } roomId)
        {
            if (!viewer.WasSentOn)
            {
                viewer.Queue.OfferError(new LiveErrorMessage(LiveErrorCodes.NotWatchingRoom, pickFirst));
            }

            return false;
        }

        // A viewer only watches a room that is here, unless not everything is here yet.
        room = _rooms.GetValueOrDefault(roomId);
        return true;
    }

    private void Receive(ReadOnlyMemory<byte> bytes)
    {
        lock (_gate)
        {
            try
            {
                Take(JsonSerializer.Deserialize<KeeperEnvelope>(bytes.Span, LiveViewJson.Default)
                    ?? throw new JsonException("The message is empty."));
            }
            catch (Exception ex)
            {
                // Whatever it said is missing now.
                _logger.LogError(ex, "A message of the keeper could not be taken in. Asking for everything again.");
                _hole.TrySetResult();
            }
        }
    }

    private void Take(KeeperEnvelope envelope)
    {
        if (envelope.Keeper < _keeper || (envelope.Keeper == _keeper && envelope.Number <= _number))
        {
            // Late, or a second time.
            return;
        }

        if (envelope.Message is Everything everything)
        {
            (_keeper, _number) = (envelope.Keeper, envelope.Number);
            TakeAll(everything);
            if (_hole.Task.IsCompleted)
            {
                _hole = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return;
        }

        if (_hole.Task.IsCompleted)
        {
            return;
        }

        if (envelope.Keeper != _keeper || envelope.Number != _number + 1)
        {
            _hole.TrySetResult();
            return;
        }

        _number = envelope.Number;
        switch (envelope.Message)
        {
            case LiveRooms rooms:
                TakeRooms(rooms);
                break;
            case RoomContents contents when _rooms.TryGetValue(contents.SessionState.RoomId, out var room):
                room.Contents = contents;
                break;
            case ForViewers { Message: var message }:
                TakeChange(message);
                break;
        }
    }

    private void TakeAll(Everything everything)
    {
        foreach (var contents in everything.Contents)
        {
            _rooms[contents.SessionState.RoomId] = new RoomCopy { Contents = contents };
        }

        TakeRooms(everything.Rooms);
        foreach (var roomId in _viewers.WatchedRooms.Where(roomId => !_rooms.ContainsKey(roomId)))
        {
            SendAway(roomId);
        }

        // Those who watch may have missed any of it.
        foreach (var contents in everything.Contents)
        {
            _viewers.BroadcastSessionState(contents.SessionState);
            if (contents.Tower is { } tower)
            {
                _viewers.BroadcastTower(tower);
            }

            foreach (var laps in contents.Laps)
            {
                _viewers.BroadcastLapHistory(laps);
            }

            foreach (var slow in contents.Slow)
            {
                _viewers.BroadcastCar(slow);
            }
        }
    }

    private void TakeRooms(LiveRooms rooms)
    {
        _movedTo = rooms.MovedTo;
        foreach (var roomId in _rooms.Keys.Except(rooms.All.Select(room => room.RoomId)).ToArray())
        {
            _rooms.Remove(roomId);
            SendAway(roomId);
        }

        foreach (var summary in rooms.All)
        {
            _rooms.TryAdd(summary.RoomId, new RoomCopy
            {
                Contents = new RoomContents(new SessionStateMessage(summary.RoomId, null, null), null, [], [], []),
            });
        }

        var list = new RoomListMessage([.. rooms.All.Where(room => !rooms.Hidden.Contains(room.RoomId))]);
        if (_list is not { Rooms.Count: 0 } || list.Rooms.Count > 0)
        {
            _viewers.BroadcastRoomList(list);
        }

        _list = list;
    }

    /// <summary>Sends the viewers of a room that is gone to the one that it became part of, or tells them that it ended.</summary>
    private void SendAway(string roomId)
    {
        if (_movedTo.TryGetValue(roomId, out var movedTo))
        {
            _viewers.MoveRoom(roomId, movedTo);
        }
        else
        {
            _viewers.EvictRoom(roomId);
        }
    }

    private void TakeChange(LiveViewMessage message)
    {
        switch (message)
        {
            case SessionStateMessage state when Find(state.RoomId, out var room):
                room.SessionState = state;
                _viewers.BroadcastSessionState(state);
                break;
            case TowerSnapshotMessage tower when Find(tower.RoomId, out var room):
                room.Tower = tower;
                room.Drivers.UnionWith(tower.Drivers.Select(row => row.DriverKey));
                _viewers.BroadcastTower(tower);
                break;
            case LapHistoryMessage laps when Find(laps.RoomId, out var room):
                room.Laps[laps.DriverKey] = laps;
                _viewers.BroadcastLapHistory(laps);
                break;
            case CarFrameMessage car when Find(car.RoomId, out var room):
                if (car.Rate is LiveRate.Slow)
                {
                    room.Slow[car.DriverKey] = car;
                }

                _viewers.BroadcastCar(car);
                break;
        }

        bool Find(string roomId, [NotNullWhen(true)] out RoomCopy? room) => _rooms.TryGetValue(roomId, out room);
    }

    private static LiveErrorMessage Unknown(string roomId) =>
        new(LiveErrorCodes.UnknownRoom, "That session is no longer live.", RoomId: roomId);

    private static LiveErrorMessage UnknownDriver() =>
        new(LiveErrorCodes.UnknownDriver, "That driver is not in this session.");

    private static TaskCompletionSource CompletedHole()
    {
        var hole = new TaskCompletionSource();
        hole.SetResult();
        return hole;
    }

    private sealed class RoomCopy
    {
        public required RoomContents Contents
        {
            set
            {
                SessionState = value.SessionState;
                Tower = value.Tower;
                WithTelemetry = [.. value.WithTelemetry];
                Laps = value.Laps.ToDictionary(laps => laps.DriverKey);
                Slow = value.Slow.ToDictionary(car => car.DriverKey);
                Drivers = [.. Laps.Keys, .. Tower?.Drivers.Select(row => row.DriverKey) ?? []];
            }
        }

        public SessionStateMessage SessionState { get; set; } = null!;

        public TowerSnapshotMessage? Tower { get; set; }

        /// <summary>The drivers whose own collector is connected.</summary>
        public HashSet<string> WithTelemetry { get; private set; } = [];

        public Dictionary<string, LapHistoryMessage> Laps { get; private set; } = [];

        public Dictionary<string, CarFrameMessage> Slow { get; private set; } = [];

        /// <summary>Everybody who has been seen in the timing.</summary>
        public HashSet<string> Drivers { get; private set; } = [];

        public bool Knows(string driverKey) => Drivers.Contains(driverKey) || WithTelemetry.Contains(driverKey);
    }
}
