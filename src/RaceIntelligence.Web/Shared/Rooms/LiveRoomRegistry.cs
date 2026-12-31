using Microsoft.Extensions.Options;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Publishers;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// Every live session, and who is in which. This is what the keeper has.
/// </summary>
/// <remarks>
/// <para>
/// Hubs pass on what their collectors send. The registry decides which room it belongs to, applies it, and tells every
/// hub what has changed. It knows nothing about viewers. Those are answered from the copy that each hub has
/// (<see cref="Viewers.LiveRoomCopies"/>).
/// </para>
/// <para>
/// Everything here is in memory. What another keeper needs to go on with the same races is saved (<see cref="Save"/>), and
/// forgotten with the race. The archive path already stores what is worth keeping forever.
/// </para>
/// </remarks>
public sealed class LiveRoomRegistry(
    KeeperLink hubs,
    IOptions<LiveHubOptions> options,
    TimeProvider timeProvider,
    ILogger<LiveRoomRegistry> logger)
{
    /// <summary>How often a room is compared with the others on the same track.</summary>
    private static readonly TimeSpan CompareInterval = TimeSpan.FromSeconds(1);

    /// <summary>How long a new room stays off the list, while it could still become part of another one.</summary>
    private static readonly TimeSpan HiddenFor = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a room is kept for its collectors after a change of keeper. They wait up to 30 seconds between two tries to
    /// connect again, and all hubs may have been restarted.
    /// </summary>
    private static readonly TimeSpan KeptAfterRestore = TimeSpan.FromMinutes(2);

    /// <summary>How long after the end of the newest connection an older one of the same collector could still turn up.</summary>
    private static readonly TimeSpan OldConnectionGoneAfter = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Held in every method. The keeper does one thing at a time, and sends what it changes before it does the next. So
    /// the hubs hear of the changes in their order, and <see cref="Everything"/> fits what comes before and after it.
    /// </summary>
    private readonly Lock _gate = new();

    private readonly Dictionary<string, LiveRoom> _rooms = [with(StringComparer.Ordinal)];

    /// <summary>Which room each connected publisher is currently in, so a frame can be routed without its session announcement.</summary>
    private readonly Dictionary<Guid, Placement> _placements = [];

    /// <summary>
    /// The newest connection of each collector, also after it has ended. An older one, that some hub has not noticed the
    /// end of, may not come back.
    /// </summary>
    private readonly Dictionary<Guid, NewestConnection> _newestConnections = [];

    /// <summary>The highest number that any of them has had.</summary>
    private long _highestConnection;

    /// <summary>The room of everybody's session, for whoever loses the connection and comes back.</summary>
    private readonly Dictionary<(Guid ClientId, Guid RecordingId), LiveRoom> _knownSessions = [];

    /// <summary>Where rooms have gone that became part of another one.</summary>
    private readonly Dictionary<string, string> _movedTo = [with(StringComparer.Ordinal)];

    /// <summary>What was last logged about two publishers, so that it is said once and not every second.</summary>
    private readonly Dictionary<(Guid, Guid), SessionMatch> _logged = [];

    /// <summary>One publisher in a room. The identity is that of its connection.</summary>
    private sealed record Placement(LivePublisherIdentity Identity, Guid RecordingId, LiveRoom Room);

    /// <param name="Number">Its number.</param>
    /// <param name="EndedAtUtc">When it ended, or null while it is open.</param>
    private sealed record NewestConnection(long Number, DateTimeOffset? EndedAtUtc = null);

    private readonly LiveHubOptions _options = options.Value;

    /// <summary>How many rooms are live.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _rooms.Count;
            }
        }
    }

    /// <summary>Finds a room by its id.</summary>
    public LiveRoom? FindByRoomId(string roomId)
    {
        ArgumentNullException.ThrowIfNull(roomId);

        lock (_gate)
        {
            return _rooms.GetValueOrDefault(roomId);
        }
    }

    /// <summary>Goes on with the races that another hub was the keeper of.</summary>
    internal void Restore(SavedRaces races)
    {
        lock (_gate)
        {
            var now = timeProvider.GetUtcNow();
            foreach (var saved in races.Rooms)
            {
                var room = new LiveRoom(saved, now + KeptAfterRestore, timeProvider);
                _rooms[room.RoomId] = room;
                foreach (var (clientId, recordingId) in saved.Sessions)
                {
                    _knownSessions[(clientId, recordingId)] = room;
                }
            }

            foreach (var (from, to) in races.MovedTo)
            {
                _movedTo[from] = to;
            }

            foreach (var (clientId, connection) in races.NewestConnections)
            {
                _newestConnections[clientId] = new NewestConnection(connection, now);
                _highestConnection = Math.Max(_highestConnection, connection);
            }
        }
    }

    /// <summary>What the next keeper needs to go on.</summary>
    internal SavedRaces ToSaved()
    {
        lock (_gate)
        {
            var sessions = _knownSessions.ToLookup(known => known.Value, known => new SavedSession(known.Key.ClientId, known.Key.RecordingId));
            return new SavedRaces(
                [.. _rooms.Values.Select(room => room.ToSaved([.. sessions[room]]))],
                _movedTo.ToDictionary(),
                _newestConnections.ToDictionary(newest => newest.Key, newest => newest.Value.Number));
        }
    }

    /// <summary>Saves the races for the next keeper.</summary>
    internal void Save()
    {
        lock (_gate)
        {
            hubs.Save(ToSaved());
        }
    }

    /// <summary>Sends all there is, for a hub that has nothing or missed something.</summary>
    public void SendEverything(AnsweredQuestion? answers = null)
    {
        lock (_gate)
        {
            var now = timeProvider.GetUtcNow();
            SendAndSave(new Everything(BuildRooms(now) with { Answers = answers }, [.. _rooms.Values.Select(room => room.Contents(now))]));
        }
    }

    /// <summary>
    /// For all that says which rooms there are. Otherwise the next keeper could know nothing of a room that viewers have open,
    /// or bring back one that was closed.
    /// </summary>
    private void SendAndSave(KeeperMessage message) => hubs.Send(message, ToSaved());

    /// <summary>Which rooms there are, most recently updated first.</summary>
    internal LiveRooms BuildRooms(DateTimeOffset now)
    {
        return new LiveRooms(
            [.. _rooms.Values.Select(room => room.Summarize()).OrderByDescending(summary => summary.LastUpdatedAtUtc)],
            [.. _rooms.Values.Where(MayStillJoin).Select(room => room.RoomId)],
            _movedTo,
            _highestConnection);

        // It would only be on the list for a moment.
        bool MayStillJoin(LiveRoom room) =>
            !room.HasTiming
            && now - room.CreatedAtUtc < HiddenFor
            && _rooms.Values.Any(other => other != room && other.Key == room.Key);
    }

    /// <summary>Sends which rooms there are.</summary>
    public void SendRooms(AnsweredQuestion? answers = null)
    {
        lock (_gate)
        {
            SendAndSave(BuildRooms(timeProvider.GetUtcNow()) with { Answers = answers });
        }
    }

    /// <summary>Whether the same collector has connected again since. Some hub has not noticed the end of this connection.</summary>
    private bool IsReplaced(LivePublisherIdentity identity) =>
        _newestConnections.TryGetValue(identity.ClientId, out var newest) && newest.Number > identity.Connection;

    /// <summary>
    /// Places a publisher in the room of the session that it announces, moving it out of any previous one.
    /// </summary>
    /// <remarks>
    /// It is the room that it was in with this session before, or a new one. Only its timing can show that
    /// somebody else is in the same session, and then the two rooms become one.
    /// </remarks>
    /// <returns>The room, or null when the collector has connected again since.</returns>
    public LiveRoom? Announce(LivePublisherIdentity identity, LiveSessionFrame frame)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            if (IsReplaced(identity))
            {
                return null;
            }

            var key = RoomKey.From(frame, identity.ReplayId);
            var room = key.ReplayId is null
                ? _knownSessions.GetValueOrDefault((identity.ClientId, frame.RecordingId))
                : _rooms.Values.FirstOrDefault(open => open.Key == key);
            room ??= new LiveRoom(RoomIdFor(key), key, timeProvider.GetUtcNow(), timeProvider);
            Place(identity, frame, room);
            return room;
        }
    }

    internal void Place(LivePublisherIdentity identity, LiveSessionFrame frame, LiveRoom room)
    {
        lock (_gate)
        {
            // A client that changes session mid-connection — qualifying into race — has to leave the
            // room it was in, or it would go on counting as a publisher of a session it no longer sees.
            var previous = _placements.GetValueOrDefault(identity.ClientId)?.Room;

            _rooms.TryAdd(room.RoomId, room);
            _knownSessions[(identity.ClientId, frame.RecordingId)] = room;
            _placements[identity.ClientId] = new Placement(identity, frame.RecordingId, room);
            _newestConnections[identity.ClientId] = new NewestConnection(identity.Connection);
            _highestConnection = Math.Max(_highestConnection, identity.Connection);

            if (previous is not null && previous != room)
            {
                ComeOrGo(previous, at => previous.RemovePublisher(identity.ClientId, at));
            }

            ComeOrGo(room, at => room.Announce(identity, frame, at));

            logger.LogInformation(
                "Publisher {ClientName} ({ClientId}) is publishing {Track} {Layout} as room {RoomId}.",
                identity.ClientName, identity.ClientId, room.Key.TrackName, room.Key.LayoutName, room.RoomId);
        }
    }

    /// <summary>Applies a standings snapshot from a publisher and fans the new tower out.</summary>
    /// <remarks>
    /// A frame from a publisher that has not announced a session is dropped rather than buffered.
    /// The hub has nowhere to put it — a room is a session, and the announcement is what names one
    /// — and the collector re-announces on every connection, so the gap is bounded by a single
    /// frame rather than a whole race.
    /// </remarks>
    /// <param name="identity">Who sent it.</param>
    /// <param name="frame">What it sent.</param>
    /// <param name="number">The number of the message with which its hub sent it. A later one is higher.</param>
    public void ApplyStandings(LivePublisherIdentity identity, LiveStandingsFrame frame, long number = 0)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            ApplyStandings(identity, frame, number, TimeSpan.Zero);
        }
    }

    private void ApplyStandings(LivePublisherIdentity identity, LiveStandingsFrame frame, long number, TimeSpan age)
    {
        if (_placements.GetValueOrDefault(identity.ClientId)?.Room is not { } room)
        {
            return;
        }

        var isFirst = !room.HasTiming;
        if (room.ApplyStandings(identity, frame, number, age, timeProvider.GetUtcNow()) is not { } update)
        {
            return;
        }

        Send(update);
        if (isFirst)
        {
            SendRooms();
        }

        if (_rooms.Count > 1 && room.Key.ReplayId is null)
        {
            JoinIfSameSession(room);
        }
    }

    /// <summary>Applies a publisher's car frame and fans it out to viewers focused on that driver.</summary>
    public void ApplyCar(LivePublisherIdentity identity, LiveCarFrame frame)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            if (_placements.GetValueOrDefault(identity.ClientId)?.Room.ApplyCar(identity, frame, timeProvider.GetUtcNow()) is { } message)
            {
                hubs.Send(new ForViewers(message));
            }
        }
    }

    /// <summary>
    /// Makes it so that exactly these collectors are connected through one hub, each with the latest that it sent. What is
    /// so already is left alone.
    /// </summary>
    public void TakeList(Guid hubId, IReadOnlyList<ConnectedCollector> collectors)
    {
        ArgumentNullException.ThrowIfNull(collectors);

        lock (_gate)
        {
            var connected = collectors.Select(collector => collector.Collector.Connection).ToHashSet();
            foreach (var placement in _placements.Values
                .Where(placement => placement.Identity.HubId == hubId && !connected.Contains(placement.Identity.Connection)).ToArray())
            {
                Remove(placement.Identity, recordingId: null);
            }

            foreach (var (identity, session, standings, standingsAge, standingsNumber, slow) in collectors)
            {
                if (IsReplaced(identity))
                {
                    continue;
                }

                if (_placements.GetValueOrDefault(identity.ClientId) is not { } placement
                    || placement.Identity != identity
                    || placement.RecordingId != session.RecordingId)
                {
                    Announce(identity, session);
                }

                var room = _placements[identity.ClientId].Room;
                if (standings is not null && room.IsNews(identity, standings, standingsNumber))
                {
                    ApplyStandings(identity, standings, standingsNumber, standingsAge);
                }

                // It can have become part of another one with that.
                room = _placements[identity.ClientId].Room;
                if (slow is not null && room.IsNews(identity, slow))
                {
                    ApplyCar(identity, slow);
                }
            }
        }
    }

    /// <summary>Removes a publisher whose connection has ended.</summary>
    /// <remarks>Only that connection. The collector may be back on a new one before the end of the old one is noticed.</remarks>
    public void RemovePublisher(LivePublisherIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        Remove(identity, recordingId: null);
    }

    /// <summary>Removes a publisher that has left its session, unless it is in another one already.</summary>
    public void LeaveSession(LivePublisherIdentity identity, Guid recordingId)
    {
        ArgumentNullException.ThrowIfNull(identity);

        Remove(identity, recordingId);
    }

    private void Remove(LivePublisherIdentity identity, Guid? recordingId)
    {
        lock (_gate)
        {
            if (!_placements.TryGetValue(identity.ClientId, out var placement)
                || placement.Identity != identity
                || (recordingId is { } session && session != placement.RecordingId))
            {
                return;
            }

            _placements.Remove(identity.ClientId);
            _newestConnections[identity.ClientId] = new NewestConnection(identity.Connection, timeProvider.GetUtcNow());
            foreach (var pair in _logged.Keys.Where(pair => pair.Item1 == identity.ClientId || pair.Item2 == identity.ClientId).ToArray())
            {
                _logged.Remove(pair);
            }

            ComeOrGo(placement.Room, at => placement.Room.RemovePublisher(identity.ClientId, at));
        }
    }

    /// <summary>Makes one room of this one and another, when somebody in it is in the same session as somebody there.</summary>
    /// <remarks>
    /// Checked again and again, because two that are in the same session don't always see it at first: one of
    /// them has only just joined, or is in a menu.
    /// </remarks>
    private void JoinIfSameSession(LiveRoom room)
    {
        var now = timeProvider.GetUtcNow();
        if (now - room.ComparedAtUtc < CompareInterval)
        {
            return;
        }

        room.ComparedAtUtc = now;
        foreach (var other in _rooms.Values.Where(other => other != room && other.Key == room.Key).ToArray())
        {
            if (AreSameSession(room, other, now))
            {
                // The one with the most to show stays.
                var (stays, goes) = (room.LapsRecorded, other.LapsRecorded) switch
                {
                    var (here, there) when here != there => here > there ? (room, other) : (other, room),
                    _ => room.CreatedAtUtc < other.CreatedAtUtc ? (room, other) : (other, room),
                };
                Join(stays, goes);
                return;
            }
        }
    }

    /// <summary>One pair has to be in the same session for certain, and nothing may speak against it for any other.</summary>
    private bool AreSameSession(LiveRoom room, LiveRoom other, DateTimeOffset now)
    {
        var same = false;
        var different = false;
        var others = other.Views(now);
        foreach (var (identity, view) in room.Views(now))
        {
            foreach (var (otherIdentity, otherView) in others)
            {
                var comparison = SessionMatcher.Compare(view, otherView);
                same |= comparison.Match is SessionMatch.Same;
                different |= view.IsCurrent && otherView.IsCurrent
                    && comparison.Match is not (SessionMatch.Same or SessionMatch.OnlyWatches or SessionMatch.SameDriver);
                Log(identity, view, otherIdentity, otherView, comparison);
            }
        }

        return same && !different;

        void Log(LivePublisherIdentity one, SessionView view, LivePublisherIdentity two, SessionView otherView, SessionComparison comparison)
        {
            var pair = one.ClientId.CompareTo(two.ClientId) < 0 ? (one.ClientId, two.ClientId) : (two.ClientId, one.ClientId);
            if (_logged.TryGetValue(pair, out var before) && before == comparison.Match)
            {
                return;
            }

            _logged[pair] = comparison.Match;
            logger.LogInformation(
                "{One} and {Two} on {Track}: {Match}. {One} sees {Two}: {Sees}, the other way round: {Seen}. {Shared} cars in both, {Together} of {Placed} in the same place. Time left differs by {Seconds:0.0} s. Session number {Number} and {OtherNumber}. In a menu: {Menu}, {OtherMenu}.",
                one.ClientName, two.ClientName, room.Key.TrackName, comparison.Match,
                one.ClientName, two.ClientName,
                otherView.Me is { } them && view.Cars.ContainsKey(them),
                view.Me is { } me && otherView.Cars.ContainsKey(me),
                comparison.SharedCars, comparison.CarsTogether, comparison.CarsWithPlaces, comparison.SecondsApart,
                view.Iteration, otherView.Iteration, !view.IsCurrent, !otherView.IsCurrent);
        }
    }

    private void Join(LiveRoom stays, LiveRoom goes)
    {
        _movedTo[goes.RoomId] = stays.RoomId;
        foreach (var (from, _) in _movedTo.Where(moved => moved.Value == goes.RoomId).ToArray())
        {
            _movedTo[from] = stays.RoomId;
        }

        _rooms.Remove(goes.RoomId);
        foreach (var (client, placement) in _placements.Where(placed => placed.Value.Room == goes).ToArray())
        {
            _placements[client] = placement with { Room = stays };
        }

        foreach (var known in _knownSessions.Where(known => known.Value == goes).Select(known => known.Key).ToArray())
        {
            _knownSessions[known] = stays;
        }

        ComeOrGo(stays, at => stays.Join(goes.TakeAll(), at));
        logger.LogInformation("Room {RoomId} is the same session as room {MovedTo} and is now part of it.", goes.RoomId, stays.RoomId);
    }

    /// <summary>
    /// Forgets rooms that have received nothing for longer than the configured expiry, and tells every
    /// hub how the ones that are left are doing.
    /// </summary>
    /// <returns>How many rooms were removed.</returns>
    /// <remarks>
    /// Expiry is measured from the last frame, or from the last publisher leaving when that was later, which is
    /// what gives a reconnecting collector a window to rejoin the room it was already in. Viewers
    /// watching keep their subscription across that reconnect and never see the session flicker
    /// out of the list.
    /// <para>
    /// The list says how many cars a session has and when it last sent something. Both change without
    /// anyone joining or leaving, so it is sent on every sweep. Also when there is no room, because it is how a hub
    /// notices that it missed the last message before a pause.
    /// </para>
    /// </remarks>
    public int RemoveExpiredRooms()
    {
        lock (_gate)
        {
            var now = timeProvider.GetUtcNow();
            int removed = 0;

            foreach (var (roomId, room) in _rooms)
            {
                if (now - room.AbandonedSinceUtc < _options.RoomExpiry || now < room.KeptUntilUtc || room.HasPublishers)
                {
                    continue;
                }

                _rooms.Remove(roomId);
                foreach (var known in _knownSessions.Where(known => known.Value == room).Select(known => known.Key).ToArray())
                {
                    _knownSessions.Remove(known);
                }

                foreach (var (from, _) in _movedTo.Where(moved => moved.Value == roomId).ToArray())
                {
                    _movedTo.Remove(from);
                }

                removed++;
                logger.LogInformation(
                    "Room {RoomId} ({Track} {Layout}) expired after {Expiry} with no frames.",
                    roomId, room.Key.TrackName, room.Key.LayoutName, _options.RoomExpiry);
            }

            foreach (var (client, connection) in _newestConnections)
            {
                if (now - connection.EndedAtUtc > OldConnectionGoneAfter)
                {
                    _newestConnections.Remove(client);
                }
            }

            SendRooms();
            return removed;
        }
    }

    /// <summary>
    /// Changes who is in a room. That changes more than what viewers are told, so the hubs get all of the room first.
    /// </summary>
    /// <param name="room">The room.</param>
    /// <param name="change">Changes it.</param>
    private void ComeOrGo(LiveRoom room, Func<DateTimeOffset, LiveRoomUpdate> change)
    {
        var now = timeProvider.GetUtcNow();
        var update = change(now);
        SendAndSave(BuildRooms(now) with { Changed = room.Contents(now) });
        Send(update);
    }

    /// <summary>
    /// Sends what one frame has changed: the session's state, the tower, then any lap that just completed.
    /// </summary>
    /// <remarks>
    /// Session state first, so a tower never arrives before the lap length its average speeds are
    /// derived from; the tower before the histories, so a row appears before the history that expands
    /// it.
    /// </remarks>
    private void Send(LiveRoomUpdate update)
    {
        if (update.SessionState is { } sessionState)
        {
            hubs.Send(new ForViewers(sessionState));
        }

        if (update.Tower is { } tower)
        {
            hubs.Send(new ForViewers(tower));
        }

        foreach (var history in update.LapHistories)
        {
            hubs.Send(new ForViewers(history));
        }
    }

    /// <summary>
    /// A fresh opaque room id. A replay's has the replay's own id in it, so that whoever started it knows
    /// where to look, and a word in front, so that it can never be the id of a session being driven.
    /// </summary>
    /// <remarks>
    /// Opaque rather than derived from the room key, so a room id says nothing about the session
    /// and cannot be guessed by someone who knows what track a race is at.
    /// </remarks>
    private static string RoomIdFor(RoomKey key) =>
        key.ReplayId is { } replayId ? $"replay-{replayId:n}" : Guid.NewGuid().ToString("n");
}
