using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Publishers;

namespace RaceIntelligence.Web.Shared.Viewers;

/// <summary>
/// This hub's copy of every live race. Viewers are answered from it, and get what the keeper sends when it changes.
/// </summary>
/// <remarks>
/// It only repeats what the keeper says. When a message is missing, the copy stays as it is until it can be replaced by a
/// whole one, and before the first one viewers wait. Nobody is told that a session is gone because this hub doesn't know:
/// a viewer may have been at another hub that heard of it first. So the keeper is asked, and what it doesn't know either
/// is refused.
/// </remarks>
public sealed class LiveRoomCopies
{
    private readonly LiveViewerRegistry _viewers;
    private readonly ConnectionNumbers _connections;
    private readonly Guid _hubId;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LiveRoomCopies> _logger;

    /// <summary>
    /// Held while a message is taken in and passed on, and while a viewer begins to watch something. So a viewer gets
    /// everything that comes after what it was answered. A viewer's own lock comes after this one.
    /// </summary>
    private readonly Lock _gate = new();

    private readonly Dictionary<string, RoomCopy> _rooms = [with(StringComparer.Ordinal)];
    private IReadOnlyDictionary<string, string> _movedTo = new Dictionary<string, string>();
    private RoomListMessage? _list;

    private long _heardAt;
    private long _keeper;
    private long _number;

    /// <summary>Whether something is missing, so that the keeper has to be asked for everything.</summary>
    private bool _missesSomething = true;

    /// <summary>
    /// What viewers asked for and this hub doesn't know, each with the number of the question whose answer decides whether it
    /// exists. The answer to an earlier one may be older than what they asked for.
    /// </summary>
    private readonly Dictionary<Request, long> _waiting = [];
    private long _lastQuestion;
    private TaskCompletionSource _hasQuestion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Begins to listen to the keeper.</summary>
    public LiveRoomCopies(LiveViewerRegistry viewers, ConnectionNumbers connections, HubLink keeper, ILiveBus bus, TimeProvider timeProvider, ILogger<LiveRoomCopies> logger)
    {
        ArgumentNullException.ThrowIfNull(keeper);
        ArgumentNullException.ThrowIfNull(bus);

        _viewers = viewers;
        _connections = connections;
        _hubId = keeper.HubId;
        _timeProvider = timeProvider;
        _logger = logger;
        bus.ListenAsHub(Receive);
    }

    /// <summary>Ends when there is something to ask the keeper that it has not been asked yet.</summary>
    public Task HasQuestion
    {
        get
        {
            lock (_gate)
            {
                return _hasQuestion.Task;
            }
        }
    }

    /// <summary>What to ask the keeper now, or null when there is nothing. It is asked again until it is answered.</summary>
    public HubQuestion? NextQuestion()
    {
        lock (_gate)
        {
            if (_hasQuestion.Task.IsCompleted)
            {
                _hasQuestion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return _missesSomething || _waiting.Count > 0 ? new HubQuestion(++_lastQuestion, _missesSomething) : null;
        }
    }

    /// <summary>How long nothing has come from the keeper that this hub could use.</summary>
    public TimeSpan SilentFor => _timeProvider.GetElapsedTime(Volatile.Read(ref _heardAt));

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

    /// <summary>Forgets a viewer that has disconnected.</summary>
    public void Remove(LiveViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);

        lock (_gate)
        {
            _viewers.Remove(viewer);
            ForgetRequests(viewer);
        }
    }

    private void ForgetRequests(LiveViewer viewer)
    {
        foreach (var request in _waiting.Keys)
        {
            if (request.Viewer == viewer)
            {
                _waiting.Remove(request);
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
            // What it asked for in the room before, which may be this one.
            ForgetRequests(viewer);
            if (_rooms.TryGetValue(roomId, out var room))
            {
                viewer.WatchRoom(roomId);
                ShowRoom(viewer, room);
            }
            else if (_movedTo.TryGetValue(roomId, out var movedTo))
            {
                viewer.SendOn(roomId, movedTo);
            }
            else
            {
                viewer.WatchRoom(roomId);
                AskKeeperFor(new Request(viewer, roomId), isNew: true);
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

            // Also without a collector. It may be on its way back, after the same hiccup as this viewer, and nobody
            // asks again when it is.
            var isNew = !Follows(viewer, driverKey);
            viewer.Focus(driverKey);
            if (room is null || !room.Knows(driverKey))
            {
                AskKeeperFor(new Request(viewer, viewer.RoomId!, driverKey), isNew);
                return;
            }

            ShowTelemetry(viewer, room, driverKey);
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

            var isNew = !Follows(viewer, driverKey);
            viewer.SubscribeLapHistory(driverKey);
            if (room is null || !room.Knows(driverKey))
            {
                AskKeeperFor(new Request(viewer, viewer.RoomId!, driverKey), isNew);
                return;
            }

            ShowLaps(viewer, room, driverKey);
        }
    }

    private static void ShowRoom(LiveViewer viewer, RoomCopy room)
    {
        // Before the tower, and always. A change is only sent when something changes, so whoever comes ten minutes
        // after the pit window opened would never hear of it.
        viewer.OfferSessionState(room.SessionState);
        if (room.Tower is { } tower)
        {
            viewer.OfferTower(tower);
        }
    }

    private static void ShowTelemetry(LiveViewer viewer, RoomCopy room, string driverKey)
    {
        if (room.Slow.TryGetValue(driverKey, out var latest))
        {
            viewer.OfferCar(latest);
        }

        // Answered explicitly rather than by silence. A driver with no client running looks
        // identical in the tower to one whose telemetry simply has not arrived yet, and a viewer
        // that clicked a row deserves to be told which it is instead of watching an empty panel.
        if (!room.WithTelemetry.Contains(driverKey))
        {
            viewer.Queue.OfferError(new LiveErrorMessage(
                LiveErrorCodes.NoTelemetryForDriver,
                "That driver is not running a collector, so only timing is available for them.", driverKey));
        }
    }

    /// <remarks>
    /// Sent straight away rather than waiting for the driver's next lap, which on a long circuit
    /// is minutes of an empty panel — and would be forever for a driver who has finished.
    /// </remarks>
    private static void ShowLaps(LiveViewer viewer, RoomCopy room, string driverKey) =>
        viewer.OfferLapHistory(room.Laps.GetValueOrDefault(driverKey)
            ?? new LapHistoryMessage(room.SessionState.RoomId, driverKey, [], Truncated: false));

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

        // A viewer only watches a room that is here, unless the keeper has still to answer.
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
                AskForEverything();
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
            var isForOthers = !_missesSomething && Follows(envelope);
            (_keeper, _number) = (envelope.Keeper, envelope.Number);
            if (!isForOthers)
            {
                TakeAll(everything);
                _missesSomething = false;
            }

            // Those who watch have all of it already. A race that is paused would look as if it went on.
            TakeRooms(everything.Rooms);
            Volatile.Write(ref _heardAt, _timeProvider.GetTimestamp());
            return;
        }

        if (_missesSomething)
        {
            return;
        }

        if (!Follows(envelope))
        {
            AskForEverything();
            return;
        }

        _number = envelope.Number;
        switch (envelope.Message)
        {
            case LiveRooms rooms:
                TakeRooms(rooms);
                break;
            case ForViewers { Message: var message }:
                TakeChange(message);
                break;
        }

        Volatile.Write(ref _heardAt, _timeProvider.GetTimestamp());
    }

    /// <summary>Whether nothing is missing between the last message and this one.</summary>
    private bool Follows(KeeperEnvelope envelope) => envelope.Keeper == _keeper && envelope.Number == _number + 1;

    private void AskForEverything()
    {
        if (!_missesSomething)
        {
            _missesSomething = true;
            _hasQuestion.TrySetResult();
        }
    }

    /// <summary>Lets the keeper decide whether there is what a viewer asks for. The viewer is answered then.</summary>
    /// <param name="request">What it asks for.</param>
    /// <param name="isNew">False when it has asked for it already. Then it doesn't wait longer because it asks again.</param>
    private void AskKeeperFor(Request request, bool isNew)
    {
        if (isNew)
        {
            _waiting.Remove(request);
        }

        _waiting.TryAdd(request, _lastQuestion + 1);
        _hasQuestion.TrySetResult();
    }

    private void TakeAll(Everything everything)
    {
        // Those who watch may have missed any of it.
        foreach (var contents in everything.Contents)
        {
            _rooms[contents.SessionState.RoomId] = new RoomCopy(_timeProvider) { Contents = contents };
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
        _connections.Saw(rooms.HighestConnection);
        _movedTo = rooms.MovedTo;
        if (rooms.Changed is { } changed)
        {
            _rooms[changed.SessionState.RoomId] = new RoomCopy(_timeProvider) { Contents = changed };
        }

        var gone = _rooms.Keys.Except(rooms.All.Select(room => room.RoomId)).ToArray();
        foreach (var roomId in gone)
        {
            _rooms.Remove(roomId);
        }

        foreach (var summary in rooms.All)
        {
            _rooms.TryAdd(summary.RoomId, new RoomCopy(_timeProvider)
            {
                Contents = new RoomContents(new SessionStateMessage(summary.RoomId, null, null), null, [], [], []),
            });
        }

        // Also when it is the same as before, and when it is empty. A page that hears nothing for a while goes to another hub.
        _list = new RoomListMessage([.. rooms.All.Where(room => !rooms.Hidden.Contains(room.RoomId))]);
        _viewers.BroadcastRoomList(_list);
        foreach (var roomId in gone)
        {
            if (rooms.MovedTo.TryGetValue(roomId, out var movedTo))
            {
                _viewers.MoveRoom(roomId, movedTo);
            }
            else
            {
                _viewers.EvictRoom(roomId);
            }
        }

        if (rooms.Answers is { } answer && answer.HubId == _hubId)
        {
            foreach (var (request, question) in _waiting)
            {
                if (question <= answer.Question)
                {
                    _waiting.Remove(request);
                    Answer(request);
                }
            }
        }
    }

    /// <summary>Shows a viewer what it has asked for, now that the keeper has said whether it exists, or refuses it.</summary>
    private void Answer(Request request)
    {
        var (viewer, roomId, driverKey) = request;
        if (viewer.RoomId != roomId)
        {
            return;
        }

        if (!_rooms.TryGetValue(roomId, out var room))
        {
            if (_movedTo.TryGetValue(roomId, out var movedTo))
            {
                viewer.MoveRoom(roomId, movedTo);
            }
            else
            {
                viewer.EndRoom(roomId);
            }
        }
        else if (driverKey is null)
        {
            ShowRoom(viewer, room);
        }
        else if (!Follows(viewer, driverKey))
        {
            // It has changed its mind.
        }
        else if (!room.Knows(driverKey))
        {
            viewer.Unfocus(driverKey);
            viewer.UnsubscribeLapHistory(driverKey);
            viewer.Queue.OfferError(new LiveErrorMessage(LiveErrorCodes.UnknownDriver, "That driver is not in this session."));
        }
        else
        {
            if (viewer.IsFocused(driverKey))
            {
                ShowTelemetry(viewer, room, driverKey);
            }

            if (viewer.IsSubscribedToLapHistory(driverKey))
            {
                ShowLaps(viewer, room, driverKey);
            }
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

    private static bool Follows(LiveViewer viewer, string driverKey) =>
        viewer.IsFocused(driverKey) || viewer.IsSubscribedToLapHistory(driverKey);

    /// <summary>A room, or a driver in it, that a viewer asked for.</summary>
    private readonly record struct Request(LiveViewer Viewer, string RoomId, string? DriverKey = null);

    private sealed class RoomCopy(TimeProvider time)
    {
        private long _towerCameAt;

        public required RoomContents Contents
        {
            set
            {
                SessionState = value.SessionState;
                Tower = value.Tower;
                WithTelemetry = [.. value.WithTelemetry];
                Laps = value.Laps.ToDictionary(laps => laps.DriverKey);
                Slow = value.Slow.ToDictionary(car => car.DriverKey);
                Drivers = [.. Laps.Keys, .. value.Tower?.Drivers.Select(row => row.DriverKey) ?? []];
            }
        }

        public SessionStateMessage SessionState { get; set; } = null!;

        /// <summary>The latest timing, with how old it is by now.</summary>
        public TowerSnapshotMessage? Tower
        {
            get => field is { } tower
                ? tower with { AgeSeconds = tower.AgeSeconds + time.GetElapsedTime(_towerCameAt).TotalSeconds }
                : null;
            set => (field, _towerCameAt) = (value, time.GetTimestamp());
        }

        /// <summary>The drivers whose own collector is connected.</summary>
        public HashSet<string> WithTelemetry { get; private set; } = [];

        public Dictionary<string, LapHistoryMessage> Laps { get; private set; } = [];

        public Dictionary<string, CarFrameMessage> Slow { get; private set; } = [];

        /// <summary>Everybody who has been seen in the timing.</summary>
        public HashSet<string> Drivers { get; private set; } = [];

        public bool Knows(string driverKey) => Drivers.Contains(driverKey) || WithTelemetry.Contains(driverKey);
    }
}
