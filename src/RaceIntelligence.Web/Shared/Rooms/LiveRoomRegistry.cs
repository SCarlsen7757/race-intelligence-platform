using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// Every live session the hub knows about, and the routing of publisher frames into viewers.
/// </summary>
/// <remarks>
/// <para>
/// This is the hub. Publishers call in from their receive loops; the registry decides which room a
/// frame belongs to, applies it, and hands the result to <see cref="LiveViewerRegistry"/> for
/// fan-out. Rooms know nothing about viewers and viewers know nothing about rooms — both know only
/// this class, which is what keeps a room's lifetime independent of who happens to be watching it.
/// </para>
/// <para>
/// Everything here is in memory and nothing is persisted, by explicit decision: a live frame is
/// superseded within milliseconds, the archive path already stores what is worth keeping forever,
/// and a hub restart during a race costs a reconnect rather than any data.
/// </para>
/// </remarks>
public sealed class LiveRoomRegistry(
    LiveViewerRegistry viewers,
    IOptions<LiveHubOptions> options,
    TimeProvider timeProvider,
    ILogger<LiveRoomRegistry> logger)
{
    /// <summary>How often a room is compared with the others on the same track.</summary>
    private static readonly TimeSpan CompareInterval = TimeSpan.FromSeconds(1);

    /// <summary>How long a new room stays off the list, while it could still become part of another one.</summary>
    private static readonly TimeSpan HiddenFor = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Held while somebody gets a room, changes to another or leaves, and while rooms come and go. Taken before a
    /// room's own locks, so nothing in <see cref="LiveRoom.InOrder"/> may wait for it.
    /// </summary>
    private readonly Lock _placing = new();

    private readonly ConcurrentDictionary<string, LiveRoom> _rooms = new(StringComparer.Ordinal);

    /// <summary>Which room each connected publisher is currently in, so a frame can be routed without its session announcement.</summary>
    private readonly ConcurrentDictionary<Guid, Placement> _placements = new();

    /// <summary>The room of everybody's session, for whoever loses the connection and comes back.</summary>
    private readonly Dictionary<(Guid ClientId, Guid RecordingId), LiveRoom> _knownSessions = [];

    /// <summary>Where rooms have gone that became part of another one.</summary>
    private readonly ConcurrentDictionary<string, string> _movedTo = new(StringComparer.Ordinal);

    /// <summary>What was last logged about two publishers, so that it is said once and not every second.</summary>
    private readonly Dictionary<(Guid, Guid), SessionMatch> _logged = [];

    /// <summary>One publisher in a room. The identity is that of its connection.</summary>
    private sealed record Placement(LivePublisherIdentity Identity, Guid RecordingId, LiveRoom Room)
    {
        /// <summary>Whether it was logged that the game gives the ids of other drivers. Null before anything was.</summary>
        public bool? OthersHaveIds { get; set; }
    }

    private readonly LiveHubOptions _options = options.Value;

    /// <summary>How many rooms are live.</summary>
    public int Count => _rooms.Count;

    /// <summary>Finds a room by the id a viewer subscribed with.</summary>
    public LiveRoom? FindByRoomId(string roomId)
    {
        ArgumentNullException.ThrowIfNull(roomId);

        return _rooms.GetValueOrDefault(roomId);
    }

    /// <summary>Which room this one became part of, or null when it didn't.</summary>
    public string? MovedTo(string roomId) => _movedTo.GetValueOrDefault(roomId);

    /// <summary>Builds the room list, most recently updated first.</summary>
    public RoomListMessage BuildRoomList()
    {
        var now = timeProvider.GetUtcNow();
        LiveRoom[] rooms = [.. _rooms.Values];
        var summaries = rooms
            .Where(room => !MayStillJoin(room))
            .Select(room => room.Summarize())
            .OrderByDescending(summary => summary.LastUpdatedAtUtc)
            .ToArray();

        return new RoomListMessage(summaries);

        // It would only be on the list for a moment.
        bool MayStillJoin(LiveRoom room) =>
            !room.HasTiming
            && now - room.CreatedAtUtc < HiddenFor
            && rooms.Any(other => other != room && other.Key == room.Key);
    }

    /// <summary>
    /// Places a publisher in the room of the session that it announces, moving it out of any previous one.
    /// </summary>
    /// <remarks>
    /// It is the room that it was in with this session before, or a new one. Only its timing can show that
    /// somebody else is in the same session, and then the two rooms become one.
    /// </remarks>
    public LiveRoom Announce(LivePublisherIdentity identity, LiveSessionFrame frame)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        lock (_placing)
        {
            // From a connection that the same collector has already replaced, and that nobody has noticed the end of.
            if (_placements.TryGetValue(identity.ClientId, out var current) && current.Identity.ConnectedAtUtc > identity.ConnectedAtUtc)
            {
                return current.Room;
            }

            var key = RoomKey.From(frame, identity.ReplayId);
            var room = key.ReplayId is null
                ? _knownSessions.GetValueOrDefault((identity.ClientId, frame.RecordingId))
                : _rooms.Values.FirstOrDefault(open => open.Key == key);
            room ??= new LiveRoom(RoomIdFor(key), key, timeProvider.GetUtcNow());
            Place(identity, frame, room);
            return room;
        }
    }

    internal void Place(LivePublisherIdentity identity, LiveSessionFrame frame, LiveRoom room)
    {
        lock (_placing)
        {
            // A client that changes session mid-connection — qualifying into race — has to leave the
            // room it was in, or it would go on counting as a publisher of a session it no longer sees.
            if (_placements.TryGetValue(identity.ClientId, out var previous) && previous.Room != room)
            {
                Update(previous.Room, at => previous.Room.RemovePublisher(identity.ClientId, at));
            }

            _rooms[room.RoomId] = room;
            _knownSessions[(identity.ClientId, frame.RecordingId)] = room;
            _placements[identity.ClientId] = new Placement(identity, frame.RecordingId, room);

            Update(room, at => room.Announce(identity, frame, at));
            viewers.BroadcastRoomList(BuildRoomList());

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
    public void ApplyStandings(LivePublisherIdentity identity, LiveStandingsFrame frame)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        var first = false;
        var room = ApplyToRoomOf(identity, candidate =>
        {
            first = !candidate.HasTiming;
            return Update(candidate, at => candidate.ApplyStandings(identity, frame, at));
        });
        if (room is null)
        {
            return;
        }

        if (room.Key.ReplayId is null)
        {
            LogIds(identity, frame);
        }

        if (_rooms.Count > 1 && room.Key.ReplayId is null)
        {
            JoinIfSameSession(room);
            if (first)
            {
                viewers.BroadcastRoomList(BuildRoomList());
            }
        }
    }

    /// <summary>
    /// Says how many cars have an id, at first and when the first of the others gets one. Without ids, drivers can only
    /// be recognised by their names.
    /// </summary>
    private void LogIds(LivePublisherIdentity identity, LiveStandingsFrame frame)
    {
        var drivers = frame.Drivers;
        if (drivers.Count < 2 || !_placements.TryGetValue(identity.ClientId, out var placement) || placement.OthersHaveIds is true)
        {
            return;
        }

        var othersHaveIds = drivers.Any(car => car.SimDriverId is { } id && id != frame.LocalSimDriverId);
        if (placement.OthersHaveIds == othersHaveIds)
        {
            return;
        }

        placement.OthersHaveIds = othersHaveIds;
        logger.LogInformation(
            "{ClientName} sees {Cars} cars, and the game gives the id of {WithId} of the drivers.",
            identity.ClientName, drivers.Count, drivers.Count(car => car.SimDriverId is not null));
    }

    /// <summary>Applies a publisher's car frame and fans it out to viewers focused on that driver.</summary>
    public void ApplyCar(LivePublisherIdentity identity, LiveCarFrame frame)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        CarFrameMessage? message = null;
        ApplyToRoomOf(identity, room => room.ApplyCar(identity, frame, timeProvider.GetUtcNow(), out message));
        if (message is not null)
        {
            viewers.BroadcastCar(message);
        }
    }

    /// <summary>Hands a frame to the room that its publisher is in. The room decides whether it still counts.</summary>
    /// <param name="identity">The connection that the frame came from.</param>
    /// <param name="apply">Applies it to a room, and says whether it was for that one.</param>
    /// <returns>The room that took it, or null.</returns>
    private LiveRoom? ApplyToRoomOf(LivePublisherIdentity identity, Func<LiveRoom, bool> apply)
    {
        if (!_placements.TryGetValue(identity.ClientId, out var placement))
        {
            return null;
        }

        if (apply(placement.Room))
        {
            return placement.Room;
        }

        // The room may just have become part of another one, and this can be the last frame before a pause.
        lock (_placing)
        {
            return _placements.TryGetValue(identity.ClientId, out var now) && now.Room != placement.Room && apply(now.Room)
                ? now.Room
                : null;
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
        lock (_placing)
        {
            if (!_placements.TryGetValue(identity.ClientId, out var placement)
                || !ReferenceEquals(placement.Identity, identity)
                || (recordingId is { } session && session != placement.RecordingId))
            {
                return;
            }

            _placements.TryRemove(identity.ClientId, out _);
            foreach (var pair in _logged.Keys.Where(pair => pair.Item1 == identity.ClientId || pair.Item2 == identity.ClientId).ToArray())
            {
                _logged.Remove(pair);
            }

            Update(placement.Room, at => placement.Room.RemovePublisher(identity.ClientId, at));
            viewers.BroadcastRoomList(BuildRoomList());
        }
    }

    /// <summary>Makes one room of this one and another, when somebody in it is in the same session as somebody there.</summary>
    /// <remarks>
    /// Checked again and again, because two that are in the same session don't always see it at first: one of
    /// them has only just joined, or is in a menu.
    /// </remarks>
    private void JoinIfSameSession(LiveRoom room)
    {
        lock (_placing)
        {
            var now = timeProvider.GetUtcNow();
            if (now - room.ComparedAtUtc < CompareInterval || !_rooms.ContainsKey(room.RoomId))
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
        // Gone first, so that nobody can begin to watch it after its viewers were sent away.
        _movedTo[goes.RoomId] = stays.RoomId;
        foreach (var (from, _) in _movedTo.Where(moved => moved.Value == goes.RoomId).ToArray())
        {
            _movedTo[from] = stays.RoomId;
        }

        _rooms.TryRemove(goes.RoomId, out _);

        IReadOnlyList<LivePublisherState> publishers = [];
        LapHistoryAccumulator laps = new();
        goes.InOrder(() => (publishers, laps) = goes.TakeAll());
        Update(stays, at => stays.Join(publishers, laps, at));

        foreach (var (client, placement) in _placements.Where(placed => placed.Value.Room == goes).ToArray())
        {
            _placements[client] = placement with { Room = stays };
        }

        foreach (var known in _knownSessions.Where(known => known.Value == goes).Select(known => known.Key).ToArray())
        {
            _knownSessions[known] = stays;
        }

        goes.InOrder(() => viewers.MoveRoom(goes.RoomId, stays.RoomId));
        viewers.BroadcastRoomList(BuildRoomList());
        logger.LogInformation("Room {RoomId} is the same session as room {MovedTo} and is now part of it.", goes.RoomId, stays.RoomId);
    }

    /// <summary>
    /// Forgets rooms that have received nothing for longer than the configured expiry, and tells every
    /// viewer how the ones that are left are doing.
    /// </summary>
    /// <returns>How many rooms were removed.</returns>
    /// <remarks>
    /// Expiry is measured from the last frame rather than from the last publisher leaving, which is
    /// what gives a reconnecting collector a window to rejoin the room it was already in. Viewers
    /// watching keep their subscription across that reconnect and never see the session flicker
    /// out of the list.
    /// <para>
    /// The list says how many cars a session has and when it last sent something. Both change without
    /// anyone joining or leaving, so it is sent on every sweep for as long as there is a room.
    /// </para>
    /// </remarks>
    public int RemoveExpiredRooms()
    {
        lock (_placing)
        {
            var now = timeProvider.GetUtcNow();
            int removed = 0;

            foreach (var (roomId, room) in _rooms)
            {
                if (now - room.LastUpdatedAtUtc < _options.RoomExpiry || room.HasPublishers)
                {
                    continue;
                }

                _rooms.TryRemove(roomId, out _);
                foreach (var known in _knownSessions.Where(known => known.Value == room).Select(known => known.Key).ToArray())
                {
                    _knownSessions.Remove(known);
                }

                foreach (var (from, _) in _movedTo.Where(moved => moved.Value == roomId).ToArray())
                {
                    _movedTo.TryRemove(from, out _);
                }

                removed++;
                room.InOrder(() => viewers.EvictRoom(roomId));

                logger.LogInformation(
                    "Room {RoomId} ({Track} {Layout}) expired after {Expiry} with no frames.",
                    roomId, room.Key.TrackName, room.Key.LayoutName, _options.RoomExpiry);
            }

            if (removed > 0 || !_rooms.IsEmpty)
            {
                viewers.BroadcastRoomList(BuildRoomList());
            }

            return removed;
        }
    }

    /// <summary>Changes a room and tells its viewers, in the order in which the changes are made.</summary>
    /// <returns>Whether there was a change to make.</returns>
    private bool Update(LiveRoom room, Func<DateTimeOffset, LiveRoomUpdate?> change)
    {
        var changed = false;
        room.InOrder(() =>
        {
            if (change(timeProvider.GetUtcNow()) is { } update)
            {
                changed = true;
                Broadcast(update);
            }
        });
        return changed;
    }

    /// <summary>
    /// Fans one applied frame's results out: the session's state, the tower, then any lap that just
    /// completed.
    /// </summary>
    /// <remarks>
    /// Session state first, so a tower never arrives before the lap length its average speeds are
    /// derived from; the tower before the histories, so a row appears before the history that expands
    /// it. Nothing here can block: every offer lands in a per-viewer conflating queue, and this runs
    /// on a publisher's receive loop.
    /// </remarks>
    private void Broadcast(LiveRoomUpdate update)
    {
        if (update.SessionState is { } sessionState)
        {
            viewers.BroadcastSessionState(sessionState);
        }

        if (update.Tower is { } tower)
        {
            viewers.BroadcastTower(tower);
        }

        foreach (var history in update.LapHistories)
        {
            viewers.BroadcastLapHistory(history);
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
