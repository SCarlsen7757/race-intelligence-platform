using System.Collections.Concurrent;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Viewers;

/// <summary>
/// One connected browser: what it has asked to see, and the queue feeding it.
/// </summary>
/// <remarks>
/// A viewer holds room and driver <i>keys</i>, never references to the room objects themselves.
/// Rooms come and go — a session ends, a room expires — and a viewer holding a live reference would
/// keep the whole thing alive after the last publisher had gone. Resolving by key means a
/// subscription to a room that has since vanished simply stops producing frames, which is exactly
/// what should happen.
/// </remarks>
public sealed class LiveViewer
{
    /// <summary>
    /// Drivers whose completed laps this viewer has asked for, used as a set.
    /// </summary>
    /// <remarks>
    /// Concurrent because the two sides run on different loops: the command loop adds and removes
    /// as rows are expanded, while every publisher's receive loop reads it to decide whether a lap
    /// history belongs to this viewer.
    /// </remarks>
    private readonly ConcurrentDictionary<string, byte> _lapHistoryDriverKeys =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Drivers whose full-rate channels this viewer is following, used as a set.
    /// </summary>
    /// <remarks>
    /// A set rather than a slot, so any number of cars can be read side by side. Concurrent for the
    /// same reason the lap-history set is: the command loop writes it while every publisher's
    /// receive loop reads it.
    /// </remarks>
    private readonly ConcurrentDictionary<string, byte> _focusDriverKeys =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Held while a message is checked and queued, and while the room is changed. Otherwise a message of the
    /// old room, checked just before the change, could be queued after it and replace one of the new room.
    /// </summary>
    private readonly Lock _switching = new();

    private string? _roomId;
    private volatile bool _wasSentOn;

    /// <summary>The queue this viewer's send pump drains.</summary>
    public ViewerQueue Queue { get; } = new();

    /// <summary>The room whose timing tower this viewer is watching, if any.</summary>
    public string? RoomId => Volatile.Read(ref _roomId);

    /// <summary>
    /// Whether it watches nothing because it was just told to go to another room. What it asks for until it is
    /// there was meant for the old one.
    /// </summary>
    public bool WasSentOn => _wasSentOn;

    /// <summary>Whether this viewer is following a driver's full-rate channels.</summary>
    public bool IsFocused(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        return _focusDriverKeys.ContainsKey(driverKey);
    }

    /// <summary>
    /// Switches which room this viewer watches, clearing any focus that belonged to the old one.
    /// </summary>
    /// <remarks>
    /// The focus and every lap-history subscription are cleared rather than carried over, because a
    /// driver key is only meaningful within a room. Keeping them would either resolve to nobody or,
    /// worse, to a different driver who happened to share an id — and the viewer would be shown
    /// someone else's telemetry, or someone else's stint, under the name it had selected.
    /// </remarks>
    public void WatchRoom(string? roomId) => Switch(roomId, sentOn: false);

    private void Switch(string? roomId, bool sentOn)
    {
        lock (_switching)
        {
            // Before the room, for somebody who sees that there is none asks for the reason next.
            _wasSentOn = sentOn;
            Volatile.Write(ref _roomId, roomId);
            UnfocusAll();
            UnsubscribeAllLapHistory();

            // The old room's lap length and pit window are as wrong for the new room as its telemetry
            // would be, and unlike a tower row a banner carries nothing on screen that would look out of
            // place against the session the viewer has actually switched to.
            Queue.ClearSessionState();
        }
    }

    /// <summary>
    /// Stops watching a room that has ended and says so, unless the viewer has gone to another one meanwhile.
    /// </summary>
    public void EndRoom(string roomId) => LeaveRoom(roomId, () =>
    {
        WatchRoom(null);
        Queue.OfferError(new LiveErrorMessage(
            LiveErrorCodes.RoomClosed, "The session you were watching has finished.", RoomId: roomId));
    });

    /// <summary>Stops watching a room that has become part of another one, and says which.</summary>
    public void MoveRoom(string roomId, string movedTo) =>
        LeaveRoom(roomId, () => SendOn(roomId, movedTo));

    /// <summary>Answers a viewer that asks for a room that has become part of another one.</summary>
    public void SendOn(string roomId, string movedTo)
    {
        lock (_switching)
        {
            Switch(null, sentOn: true);
            Queue.OfferRoomMoved(new RoomMovedMessage(roomId, movedTo));
        }
    }

    private void LeaveRoom(string roomId, Action leave)
    {
        ArgumentNullException.ThrowIfNull(roomId);

        lock (_switching)
        {
            if (string.Equals(RoomId, roomId, StringComparison.Ordinal))
            {
                leave();
            }
        }
    }

    /// <summary>Adds a driver to the set this viewer follows at full rate.</summary>
    /// <remarks>
    /// Re-stating an existing focus is a no-op rather than an error: a dashboard replaying its
    /// subscriptions after a reconnect must not be refused for asking for what it already has.
    /// </remarks>
    /// <param name="driverKey">Whom to follow.</param>
    /// <param name="latest">Reads what was last sent of them. Called when newer frames can already be offered, so that none is missed.</param>
    public void Focus(string driverKey, Func<IReadOnlyList<CarFrameMessage>> latest)
    {
        ArgumentNullException.ThrowIfNull(driverKey);
        ArgumentNullException.ThrowIfNull(latest);

        lock (_switching)
        {
            var isNew = _focusDriverKeys.TryAdd(driverKey, 0);
            if (!isNew)
            {
                return;
            }

            foreach (var frame in latest())
            {
                OfferCar(frame);
            }
        }
    }

    /// <summary>Removes one driver from that set, dropping any frame already waiting for them.</summary>
    public void Unfocus(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_switching)
        {
            _focusDriverKeys.TryRemove(driverKey, out _);

            // Delivered after the drop, a frame already in the queue would appear as a stray sample of a
            // car the viewer has stopped watching. Named, so the other focus keeps every frame it has.
            Queue.ClearFocus(driverKey);
        }
    }

    /// <summary>Drops every focus subscription.</summary>
    public void UnfocusAll()
    {
        lock (_switching)
        {
            _focusDriverKeys.Clear();
            Queue.ClearFocus();
        }
    }

    /// <summary>Adds a driver to the set whose completed laps this viewer receives.</summary>
    public void SubscribeLapHistory(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        _lapHistoryDriverKeys[driverKey] = 0;
    }

    /// <summary>Removes one driver from that set, dropping anything already waiting for them.</summary>
    public void UnsubscribeLapHistory(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_switching)
        {
            _lapHistoryDriverKeys.TryRemove(driverKey, out _);
            Queue.ClearLapHistory(driverKey);
        }
    }

    /// <summary>Drops every lap-history subscription.</summary>
    public void UnsubscribeAllLapHistory()
    {
        lock (_switching)
        {
            _lapHistoryDriverKeys.Clear();
            Queue.ClearLapHistory();
        }
    }

    /// <summary>Whether this viewer has asked for a driver's completed laps.</summary>
    public bool IsSubscribedToLapHistory(string driverKey) => _lapHistoryDriverKeys.ContainsKey(driverKey);

    /// <summary>Offers a tower snapshot, if this viewer is watching the room it describes.</summary>
    public void OfferTower(TowerSnapshotMessage snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_switching)
        {
            if (string.Equals(RoomId, snapshot.RoomId, StringComparison.Ordinal))
            {
                Queue.OfferTower(snapshot);
            }
        }
    }

    /// <summary>Offers the session's state, if this viewer is watching the room it describes.</summary>
    public void OfferSessionState(SessionStateMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        lock (_switching)
        {
            if (string.Equals(RoomId, message.RoomId, StringComparison.Ordinal))
            {
                Queue.OfferSessionState(message);
            }
        }
    }

    /// <summary>Offers a car frame, if this viewer is following the driver it describes.</summary>
    public void OfferCar(CarFrameMessage frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        // Both must match. Checking only the driver key would send a viewer frames from a driver
        // with the same key in a room it is not watching, which is possible whenever two sessions
        // contain the same person.
        lock (_switching)
        {
            if (string.Equals(RoomId, frame.RoomId, StringComparison.Ordinal)
                && IsFocused(frame.DriverKey))
            {
                Queue.OfferCar(frame);
            }
        }
    }

    /// <summary>Offers a lap history, if this viewer has subscribed to that driver in that room.</summary>
    public void OfferLapHistory(LapHistoryMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Room checked as well as driver, for the same reason focus frames are: two sessions can
        // contain the same person, and a key match alone would deliver another room's stint.
        lock (_switching)
        {
            if (string.Equals(RoomId, message.RoomId, StringComparison.Ordinal)
                && IsSubscribedToLapHistory(message.DriverKey))
            {
                Queue.OfferLapHistory(message);
            }
        }
    }
}
