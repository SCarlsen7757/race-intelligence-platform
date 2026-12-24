using System.Collections.Concurrent;
using System.Threading.Channels;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Viewers;

/// <summary>
/// One viewer's outbound queue: reliable for messages that say something unrepeatable, conflating
/// for the streams that describe a moment.
/// </summary>
/// <remarks>
/// <para>
/// The mirror image of the collector's <c>LiveOutbox</c>, and for the same reason. A viewer on a
/// phone over mobile data reads slower than a race produces frames, and the only two options are
/// to slow the race down or to skip frames. Skipping is not a degraded mode here — the newest
/// tower snapshot is strictly more useful than the one before it, so the frames being dropped are
/// exactly the ones nobody wanted.
/// </para>
/// <para>
/// <b>Nothing here ever blocks.</b> The caller is a publisher's receive loop, fanning one standings
/// frame out to every viewer watching the room. A single stalled viewer that could block that loop
/// would stall the room for everyone else in it — and, upstream of that, would stop the hub reading
/// from the collector's socket at all.
/// </para>
/// <para>
/// Conflation while a send is in flight falls out of the design rather than needing its own
/// mechanism: the send pump takes a message, awaits the socket, and only then looks again. Whatever
/// arrived during that await has already collapsed into the slots.
/// </para>
/// </remarks>
public sealed class ViewerQueue
{
    /// <summary>
    /// How many errors may queue before the oldest are dropped.
    /// </summary>
    /// <remarks>
    /// Errors answer a viewer's own commands, so the real rate is bounded by how fast a person can
    /// click. The capacity is a backstop against a scripted client, not a limit normal use reaches.
    /// </remarks>
    private const int ErrorCapacity = 8;

    private readonly Channel<LiveViewMessage> _errors =
        Channel.CreateBounded<LiveViewMessage>(new BoundedChannelOptions(ErrorCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });

    /// <summary>
    /// A one-slot wake signal. <see cref="BoundedChannelFullMode.DropWrite"/> makes a write a safe
    /// no-op when a wake is already pending, so a producer never throws and never waits.
    /// </summary>
    private readonly Channel<byte> _wake =
        Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });

    /// <summary>
    /// The newest lap history per driver, conflating within a driver but never across drivers.
    /// </summary>
    /// <remarks>
    /// One slot per driver rather than one slot in total, because a viewer may have several rows
    /// expanded and a single slot would let a busy driver's history evict another's indefinitely.
    /// Conflation within a driver is free of consequence: each message is a full history, so the one
    /// that survives contains everything the ones it replaced said.
    /// </remarks>
    private readonly ConcurrentDictionary<string, LapHistoryMessage> _lapHistories =
        new(StringComparer.Ordinal);

    /// <summary>The newest fast frame per driver.</summary>
    /// <remarks>
    /// One slot per driver rather than one in total, because a viewer may be comparing two cars and
    /// a single slot would interleave them into one stream of alternating samples.
    /// </remarks>
    private readonly ConcurrentDictionary<string, CarFrameMessage> _fast = new(StringComparer.Ordinal);

    /// <summary>
    /// The newest medium frame per driver. Its own slot, so a fast frame never replaces one that
    /// will not be repeated for a second.
    /// </summary>
    private readonly ConcurrentDictionary<string, CarFrameMessage> _medium = new(StringComparer.Ordinal);

    /// <summary>The newest slow frame per driver, for the same reason.</summary>
    private readonly ConcurrentDictionary<string, CarFrameMessage> _slow = new(StringComparer.Ordinal);

    private RoomListMessage? _latestRoomList;
    private SessionStateMessage? _latestSessionState;
    private TowerSnapshotMessage? _latestTower;

    private long _droppedTower;
    private long _droppedFast;

    /// <summary>
    /// Where the next scan of the fast slots begins, so two streams share the pump evenly.
    /// </summary>
    /// <remarks>
    /// The lap-history loop needs no such thing — a history arrives about once a minute per driver,
    /// so whichever the dictionary hands back first is always the only one waiting. Fast frames
    /// arrive sixty times a second per driver, and always scanning from the same end would let the
    /// first driver's slot refill before the second was ever reached, starving it completely.
    /// </remarks>
    private int _fastCursor;

    /// <summary>Frames superseded before this viewer could be sent them — how far behind it is running.</summary>
    public (long Tower, long Fast) DroppedFrames =>
        (Interlocked.Read(ref _droppedTower), Interlocked.Read(ref _droppedFast));

    /// <summary>Offers the current room list, replacing any not yet sent.</summary>
    public void OfferRoomList(RoomListMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Volatile.Write(ref _latestRoomList, message);
        Wake();
    }

    /// <summary>
    /// Offers the session's own state, replacing any not yet sent.
    /// </summary>
    /// <remarks>
    /// One slot, and no drop counter. The message is a full statement of the session's state rather
    /// than a change to it, so the one that survives conflation says everything the ones it replaced
    /// said — the same bargain lap history makes, and the reason neither is counted as a frame missed.
    /// </remarks>
    public void OfferSessionState(SessionStateMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        Volatile.Write(ref _latestSessionState, message);
        Wake();
    }

    /// <summary>Discards any session state not yet sent — a viewer leaving a room.</summary>
    /// <remarks>
    /// Without this, a viewer switching rooms could be handed the old room's pit window after the
    /// switch, and a banner has no room id on screen to give the mistake away.
    /// </remarks>
    public void ClearSessionState() => Volatile.Write(ref _latestSessionState, null);

    /// <summary>Offers a timing tower snapshot, replacing any not yet sent.</summary>
    public void OfferTower(TowerSnapshotMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (Interlocked.Exchange(ref _latestTower, message) is not null)
        {
            Interlocked.Increment(ref _droppedTower);
        }

        Wake();
    }

    /// <summary>Offers a car frame, replacing any for the same driver and rate not yet sent.</summary>
    public void OfferCar(CarFrameMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        switch (message.Rate)
        {
            case LiveRate.Fast:
                // TryAdd first rather than AddOrUpdate, whose update factory would allocate a closure
                // sixty times a second per driver just to report the replacement. A frame the reader
                // took between the two calls is counted as dropped when it was not, which a
                // diagnostic survives.
                if (!_fast.TryAdd(message.DriverKey, message))
                {
                    _fast[message.DriverKey] = message;
                    Interlocked.Increment(ref _droppedFast);
                }

                break;

            case LiveRate.Medium:
                _medium[message.DriverKey] = message;
                break;

            default:
                _slow[message.DriverKey] = message;
                break;
        }

        Wake();
    }

    /// <summary>
    /// Offers a driver's lap history, replacing any for the same driver not yet sent.
    /// </summary>
    /// <remarks>
    /// No drop counter, deliberately, where the tower and fast streams have one. Those count
    /// frames a viewer never saw; a replaced lap history is not a frame missed, because the message
    /// that replaced it restates every lap the old one carried. Counting it would report a viewer as
    /// falling behind when it has lost nothing.
    /// </remarks>
    public void OfferLapHistory(LapHistoryMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _lapHistories[message.DriverKey] = message;
        Wake();
    }

    /// <summary>Discards any lap history for a driver this viewer has stopped following.</summary>
    public void ClearLapHistory(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        _lapHistories.TryRemove(driverKey, out _);
    }

    /// <summary>Discards every lap history not yet sent — a viewer leaving a room, or collapsing everything.</summary>
    public void ClearLapHistory() => _lapHistories.Clear();

    /// <summary>
    /// Queues an error. Unlike the data streams these accumulate, because each one answers a
    /// different command and a later error does not restate an earlier one.
    /// </summary>
    public void OfferError(LiveErrorMessage message) => OfferAnswer(message);

    /// <summary>Queues where the viewer's room has gone. It is not repeated either.</summary>
    public void OfferRoomMoved(RoomMovedMessage message) => OfferAnswer(message);

    private void OfferAnswer(LiveViewMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (_errors.Writer.TryWrite(message))
        {
            Wake();
        }
    }

    /// <summary>
    /// Discards anything not yet sent for one driver a viewer has stopped following.
    /// </summary>
    /// <remarks>
    /// Without this, the frame already waiting would still be delivered — one sample of a car the
    /// viewer has dropped, arriving after the drop and reading as a glitch. Named, so unfocusing one
    /// of two compared drivers costs the other nothing.
    /// </remarks>
    public void ClearFocus(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        _fast.TryRemove(driverKey, out _);
        _medium.TryRemove(driverKey, out _);
        _slow.TryRemove(driverKey, out _);
    }

    /// <summary>Discards every car frame not yet sent — a viewer leaving a room.</summary>
    public void ClearFocus()
    {
        _fast.Clear();
        _medium.Clear();
        _slow.Clear();
    }

    /// <summary>Takes the next message to send, waiting until one exists.</summary>
    /// <remarks>
    /// Priority is errors, then the room list, the session state, the tower, lap histories, and last
    /// the car frames from fast to slow. The order is by how soon each is replaced rather than by
    /// importance: a skipped fast frame is replaced within milliseconds and a lap history not until
    /// the next lap, so preferring the fastest stream would let a slow viewer starve all the others.
    /// <para>
    /// Medium and slow frames break that rule and go last, as they do in the collector's outbox. The
    /// fast stream is worth having for its continuity, and a value sent once a second is still good a
    /// moment later.
    /// </para>
    /// </remarks>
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

    /// <summary>Takes the next message if one is ready, without waiting.</summary>
    public LiveViewMessage? TryRead()
    {
        if (_errors.Reader.TryRead(out var error))
        {
            return error;
        }

        if (Interlocked.Exchange(ref _latestRoomList, null) is { } roomList)
        {
            return roomList;
        }

        // Above the tower because it is the tower's frame of reference: a lap length the average
        // speed column needs, and a pit window every row is racing against. Sending it first costs
        // one message once, and sending it second would render a tower whose speeds are blank until
        // the following frame.
        if (Interlocked.Exchange(ref _latestSessionState, null) is { } sessionState)
        {
            return sessionState;
        }

        if (Interlocked.Exchange(ref _latestTower, null) is { } tower)
        {
            return tower;
        }

        // No ordering between drivers: each message is independent and complete, so whichever the
        // dictionary hands back first is as good an answer as any. TryRemove is what makes taking
        // one safe against another thread offering a newer history for the same driver — the loser
        // of that race is the one this viewer never needed.
        foreach (var driverKey in _lapHistories.Keys)
        {
            if (_lapHistories.TryRemove(driverKey, out var lapHistory))
            {
                return lapHistory;
            }
        }

        return TakeNextFast() ?? TakeAny(_medium) ?? TakeAny(_slow);
    }

    /// <summary>
    /// Takes whichever waiting frame comes first. Fair enough at one frame a second per driver,
    /// where there is never a backlog for one driver to hide behind.
    /// </summary>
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
    /// Takes one fast frame, starting the scan where the last one left off.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rotation is what keeps two 60 Hz streams sharing one pump. Scanning from a fixed end
    /// would return the first driver every single time — their slot refills within a frame of being
    /// drained — and the second driver's traces would never advance at all.
    /// </para>
    /// <para>
    /// One pass, and no snapshot of the keys: this runs once per message sent, and a fresh array per
    /// send is the kind of garbage the rest of this path is built to avoid. The cursor is a position
    /// rather than a key so it stays meaningful when the focused set changes underneath it.
    /// </para>
    /// </remarks>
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

            // Remembered so a cursor past the end of a shrunken set wraps rather than finding
            // nothing.
            first ??= slot.Key;
            index++;
        }

        chosen ??= first;

        if (chosen is not null && _fast.TryRemove(chosen, out var message))
        {
            _fastCursor = start + 1;
            return message;
        }

        // The chosen slot was emptied under us, which only a viewer dropping a focus can do. Falling
        // back to any waiting frame keeps the pump from returning empty-handed while one is ready.
        return TakeAny(_fast);
    }

    private void Wake() => _wake.Writer.TryWrite(0);
}
