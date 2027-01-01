using System.Collections.Concurrent;
using System.Threading.Channels;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Viewers;

/// <summary>
/// What waits to be sent to one viewer. A new message replaces the one of its kind that wasn't sent yet, except for errors.
/// Nothing here may block, as the caller serves every viewer of the room.
/// </summary>
public sealed class ViewerQueue
{
    /// <summary>When there are more, the oldest are dropped.</summary>
    private const int ErrorCapacity = 8;

    private readonly Channel<LiveErrorMessage> _errors =
        Channel.CreateBounded<LiveErrorMessage>(new BoundedChannelOptions(ErrorCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });

    /// <summary>Has one place, and a write to a full one does nothing, so waking never waits.</summary>
    private readonly Channel<byte> _wake =
        Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });

    /// <summary>The newest lap history of each driver.</summary>
    private readonly ConcurrentDictionary<string, LapHistoryMessage> _lapHistories =
        new(StringComparer.Ordinal);

    /// <summary>The newest fast frame of each driver.</summary>
    private readonly ConcurrentDictionary<string, CarFrameMessage> _fast = new(StringComparer.Ordinal);

    /// <summary>The newest slow frame of each driver. Apart from the fast ones, which would replace it.</summary>
    private readonly ConcurrentDictionary<string, CarFrameMessage> _slow = new(StringComparer.Ordinal);

    private RoomMovedMessage? _latestRoomMoved;
    private RoomListMessage? _latestRoomList;
    private SessionStateMessage? _latestSessionState;
    private TowerSnapshotMessage? _latestTower;

    private long _droppedTower;
    private long _droppedFast;

    /// <summary>Where the next search of <see cref="_fast"/> begins.</summary>
    private int _fastCursor;

    /// <summary>How many frames were replaced before they could be sent.</summary>
    public (long Tower, long Fast) DroppedFrames =>
        (Interlocked.Read(ref _droppedTower), Interlocked.Read(ref _droppedFast));

    public void OfferRoomList(RoomListMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Volatile.Write(ref _latestRoomList, message);
        Wake();
    }

    public void OfferSessionState(SessionStateMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Volatile.Write(ref _latestSessionState, message);
        Wake();
    }

    /// <summary>For a viewer who leaves the room.</summary>
    public void ClearSessionState() => Volatile.Write(ref _latestSessionState, null);

    public void OfferTower(TowerSnapshotMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (Interlocked.Exchange(ref _latestTower, message) is not null)
        {
            Interlocked.Increment(ref _droppedTower);
        }

        Wake();
    }

    public void OfferCar(CarFrameMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        switch (message.Rate)
        {
            case LiveRate.Fast:
                // AddOrUpdate would allocate a closure for every frame. A frame that is read between the two calls is counted as
                // dropped, which is only a wrong statistic.
                if (!_fast.TryAdd(message.DriverKey, message))
                {
                    _fast[message.DriverKey] = message;
                    Interlocked.Increment(ref _droppedFast);
                }

                break;

            default:
                _slow[message.DriverKey] = message;
                break;
        }

        Wake();
    }

    public void OfferLapHistory(LapHistoryMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _lapHistories[message.DriverKey] = message;
        Wake();
    }

    /// <summary>For a viewer who stops following the driver.</summary>
    public void ClearLapHistory(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        _lapHistories.TryRemove(driverKey, out _);
    }

    public void ClearLapHistory() => _lapHistories.Clear();

    public void OfferError(LiveErrorMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (_errors.Writer.TryWrite(message))
        {
            Wake();
        }
    }

    /// <summary>It is sent only once, so it is kept apart from the errors, which could push it out.</summary>
    public void OfferRoomMoved(RoomMovedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Volatile.Write(ref _latestRoomMoved, message);
        Wake();
    }

    /// <summary>For a viewer who stops following the driver.</summary>
    public void ClearFocus(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        _fast.TryRemove(driverKey, out _);
        _slow.TryRemove(driverKey, out _);
    }

    /// <summary>For a viewer who leaves the room.</summary>
    public void ClearFocus()
    {
        _fast.Clear();
        _slow.Clear();
    }

    /// <summary>
    /// Takes the next message, and waits for one. What is replaced most often comes last, or it would keep the rest waiting. Slow
    /// frames come after the fast ones, as a value sent once a second is still good a moment later.
    /// </summary>
    public async ValueTask<LiveViewMessage> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (TryRead() is { } message)
            {
                return message;
            }

            await _wake.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public LiveViewMessage? TryRead()
    {
        if (_errors.Reader.TryRead(out var error))
        {
            return error;
        }

        if (Interlocked.Exchange(ref _latestRoomMoved, null) is { } moved)
        {
            return moved;
        }

        if (Interlocked.Exchange(ref _latestRoomList, null) is { } roomList)
        {
            return roomList;
        }

        // Before the timing, which needs the length of the lap.
        if (Interlocked.Exchange(ref _latestSessionState, null) is { } sessionState)
        {
            return sessionState;
        }

        if (Interlocked.Exchange(ref _latestTower, null) is { } tower)
        {
            return tower;
        }

        // A newer one can come at any moment, so only what TryRemove gives is taken.
        foreach (var driverKey in _lapHistories.Keys)
        {
            if (_lapHistories.TryRemove(driverKey, out var lapHistory))
            {
                return lapHistory;
            }
        }

        return TakeNextFast() ?? TakeAny(_slow);
    }

    private static CarFrameMessage? TakeAny(ConcurrentDictionary<string, CarFrameMessage> slots)
    {
        foreach (var driverKey in slots.Keys)
        {
            if (slots.TryRemove(driverKey, out var frame))
            {
                return frame;
            }
        }

        return null;
    }

    /// <summary>
    /// Begins after the driver that was taken last. From a fixed end, the first driver's place would be full again each time, and the
    /// second would never be sent.
    /// </summary>
    private CarFrameMessage? TakeNextFast()
    {
        var count = _fast.Count;
        if (count == 0)
        {
            return null;
        }

        var start = (int)((uint)_fastCursor % (uint)count);

        string? chosen = null;
        string? first = null;
        var index = 0;

        foreach (var slot in _fast)
        {
            if (index >= start)
            {
                chosen = slot.Key;
                break;
            }

            // For when there are fewer drivers than last time.
            first ??= slot.Key;
            index++;
        }

        chosen ??= first;

        if (chosen is not null && _fast.TryRemove(chosen, out var message))
        {
            _fastCursor = start + 1;
            return message;
        }

        // The viewer has just stopped following the chosen driver.
        return TakeAny(_fast);
    }

    private void Wake() => _wake.Writer.TryWrite(0);
}
