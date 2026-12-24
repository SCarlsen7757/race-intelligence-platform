using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts;
using RaceIntelligence.Live.Contracts.Mapping;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// One live session, and everyone publishing into it.
/// </summary>
/// <remarks>
/// <para>
/// All mutation happens under one lock. The room is written by each publisher's receive loop and
/// read by viewer commands, and the work done inside is a projection over at most a full grid —
/// microseconds. A finer-grained scheme would buy nothing and would make "the tower is internally
/// consistent" much harder to be sure of, which is the property that matters: positions and gaps
/// only mean anything as a set.
/// </para>
/// <para>
/// Nothing is sent from inside the lock. Projections are built under it and handed to the caller
/// to broadcast, so a viewer's queue is never touched while a publisher's frame is being applied.
/// </para>
/// </remarks>
public sealed class LiveRoom
{
    /// <summary>
    /// How far a publisher's standings may lag behind the newest ones and still be chosen for seeing
    /// more cars. Long enough for a short network hiccup, as standings normally arrive ten times a
    /// second.
    /// </summary>
    internal static readonly TimeSpan StandingsFreshFor = TimeSpan.FromSeconds(3);

    /// <summary>
    /// A publisher that sent nothing for this long is behind the others. Its driver is in a menu, as standings
    /// normally arrive ten times a second.
    /// </summary>
    private static readonly TimeSpan CurrentFor = TimeSpan.FromSeconds(1);

    /// <summary>How long a publisher keeps the timing without an update, while another sees as much.</summary>
    private static readonly TimeSpan SourceKeptFor = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();

    /// <summary>Taken before <see cref="_gate"/>, never while holding it.</summary>
    private readonly Lock _sending = new();
    private readonly Dictionary<Guid, LivePublisherState> _publishers = [];
    private readonly LapHistoryAccumulator _lapHistory = new();
    private readonly SessionClock _clock;

    /// <summary>The publisher viewers are getting the timing from.</summary>
    private Guid? _sourceId;
    private DateTimeOffset _shownAtUtc;

    /// <summary>The view is from before the last one, because the collector that sent that has left.</summary>
    private bool _outdated;

    private DateTimeOffset _lastUpdatedAtUtc;

    /// <summary>When the newest standings came, also when the collector that sent them has left.</summary>
    private DateTimeOffset _newestStandingsAtUtc;

    /// <summary>
    /// One lap of this layout, in meters, once any publisher has reported it.
    /// </summary>
    /// <remarks>
    /// Held on the room rather than read off a publisher, so it survives the publisher that supplied
    /// it disconnecting. The length of a lap does not stop being true when a collector's socket
    /// drops, and a dashboard computing average lap speeds from it should not have every figure
    /// blank out mid-race because somebody closed their game.
    /// </remarks>
    private float? _layoutLengthMeters;

    /// <summary>
    /// The session state as most recently handed to viewers, so an unchanged one is not re-sent.
    /// </summary>
    /// <remarks>
    /// Standings arrive ten times a second and this changes perhaps twice in a race. Comparing before
    /// broadcasting is what keeps a low-rate message low-rate — value equality on the record does the
    /// comparison, so there is no field list here to fall out of step with the message's own.
    /// </remarks>
    private SessionStateMessage? _sessionState;

    /// <summary>Creates a room for a session key.</summary>
    /// <param name="roomId">The opaque id viewers subscribe with.</param>
    /// <param name="key">The session identity this room was opened for.</param>
    /// <param name="createdAtUtc">Server time at creation, which also seeds the expiry clock.</param>
    public LiveRoom(string roomId, RoomKey key, DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(roomId);

        RoomId = roomId;
        Key = key;
        _clock = new SessionClock(sharedTime: key.ReplayId is not null);
        CreatedAtUtc = createdAtUtc;
        _lastUpdatedAtUtc = createdAtUtc;
    }

    /// <summary>The opaque id viewers subscribe with, stable for this room's lifetime.</summary>
    public string RoomId { get; }

    /// <summary>The session identity this room represents.</summary>
    public RoomKey Key { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    /// <summary>When it was last checked whether another room is the same session. Only the registry uses it.</summary>
    internal DateTimeOffset? ComparedAtUtc { get; set; }

    /// <summary>
    /// When the hub last received anything for this room, by <b>server</b> clock.
    /// </summary>
    /// <remarks>
    /// Server time, never the publisher's. Expiry is the one decision that must not be delegated to
    /// a machine the hub does not control: a gaming PC with a clock an hour fast would otherwise
    /// keep a dead room alive for an hour, and one an hour slow would have its live room swept out
    /// from under it immediately.
    /// </remarks>
    public DateTimeOffset LastUpdatedAtUtc
    {
        get
        {
            lock (_gate)
            {
                return _lastUpdatedAtUtc;
            }
        }
    }

    /// <summary>Whether any publisher is currently connected.</summary>
    public bool HasPublishers
    {
        get
        {
            lock (_gate)
            {
                return _publishers.Count > 0;
            }
        }
    }

    /// <summary>Whether anybody has ever sent timing.</summary>
    public bool HasTiming
    {
        get
        {
            lock (_gate)
            {
                return _newestStandingsAtUtc != default;
            }
        }
    }

    /// <summary>
    /// Adds or updates a publisher's session announcement.
    /// </summary>
    /// <returns>What viewers should now be sent. Empty if no standings have arrived yet.</returns>
    public LiveRoomUpdate Announce(LivePublisherIdentity identity, LiveSessionFrame frame, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            // What it saw of another session, or before it was away, says nothing about this one.
            if (!_publishers.TryGetValue(identity.ClientId, out var state)
                || !ReferenceEquals(state.Identity, identity)
                || state.Session?.RecordingId != frame.RecordingId)
            {
                state = new LivePublisherState(identity);
                _publishers[identity.ClientId] = state;
            }

            state.Session = frame;
            _lastUpdatedAtUtc = nowUtc;

            // Kept only when the frame actually carries one. A publisher whose simulator does not
            // report lap length must not erase a length another publisher already supplied, and
            // RaceRoom's own "unknown" is a non-positive value rather than an absent one.
            if (frame.LayoutLengthMeters is { } length && length > 0f)
            {
                _layoutLengthMeters = length;
            }

            return ObserveAndProjectLocked(nowUtc);
        }
    }

    /// <summary>
    /// Applies a standings snapshot from a publisher.
    /// </summary>
    /// <returns>What viewers should now be sent. Null if it is not for this room, see <see cref="PublisherOfLocked"/>.</returns>
    public LiveRoomUpdate? ApplyStandings(LivePublisherIdentity identity, LiveStandingsFrame frame, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(frame);

        lock (_gate)
        {
            if (PublisherOfLocked(identity, frame.RecordingId) is not { } state)
            {
                return null;
            }

            state.Standings = LiveStandingsContractMapper.ToCore(frame);
            state.StandingsReceivedAtUtc = nowUtc;
            _newestStandingsAtUtc = nowUtc;
            _lastUpdatedAtUtc = nowUtc;

            return ObserveAndProjectLocked(nowUtc);
        }
    }

    /// <summary>
    /// Turns a publisher's car frame into the message for the row it belongs to.
    /// </summary>
    /// <param name="identity">The connection that it came from.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="nowUtc">When it came.</param>
    /// <param name="message">
    /// The message to broadcast, or <see langword="null"/> when the simulator reports no identity for
    /// the car it is driving. There is then no tower row to attach the telemetry to, and guessing one
    /// would show a race engineer another driver's car.
    /// </param>
    /// <returns>False if it is not for this room, see <see cref="PublisherOfLocked"/>.</returns>
    public bool ApplyCar(LivePublisherIdentity identity, LiveCarFrame frame, DateTimeOffset nowUtc, out CarFrameMessage? message)
    {
        ArgumentNullException.ThrowIfNull(frame);

        message = null;

        lock (_gate)
        {
            if (PublisherOfLocked(identity, frame.RecordingId) is not { } state)
            {
                return false;
            }

            // Fast frames are not kept: the next one arrives before anybody could ask for it.
            if (frame.Rate is not LiveRate.Fast)
            {
                state.LatestCar[frame.Rate] = frame;
            }

            _lastUpdatedAtUtc = nowUtc;

            if (LocalDriverKeyFor(state, frame.SimDriverId) is { } driverKey)
            {
                message = ToMessage(driverKey, frame);
            }

            return true;
        }
    }

    /// <summary>
    /// Who a frame is from. Null for one from a connection that was replaced or of the session before, which can
    /// both still be on their way, and for somebody who has gone to another room.
    /// </summary>
    private LivePublisherState? PublisherOfLocked(LivePublisherIdentity identity, Guid recordingId) =>
        _publishers.TryGetValue(identity.ClientId, out var state)
        && ReferenceEquals(state.Identity, identity)
        && state.Session?.RecordingId == recordingId
            ? state
            : null;

    /// <summary>
    /// The last medium and slow frame for a driver, for a viewer that has just focused them.
    /// </summary>
    /// <remarks>
    /// These are sent about once a second. Without this, a viewer would look at empty panels for
    /// that long and read them as "no damage" or "no tyre data" rather than "not known yet".
    /// </remarks>
    public IReadOnlyList<CarFrameMessage> LatestCarFramesFor(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_gate)
        {
            return
            [
                .. _publishers.Values
                    .SelectMany(state => state.LatestCar.Values
                        .Where(frame => LocalDriverKeyFor(state, frame.SimDriverId) == driverKey))
                    .DistinctBy(frame => frame.Rate)
                    .Select(frame => ToMessage(driverKey, frame)),
            ];
        }
    }

    /// <summary>Removes a publisher, returning the tower without it.</summary>
    /// <remarks>
    /// The room itself survives losing its last publisher, and is swept later by
    /// <see cref="LiveRoomJanitor"/> instead. That grace period is what lets a collector whose
    /// socket dropped mid-race rejoin the room it was already in, keeping the room id — and so
    /// every viewer's subscription — intact across a reconnect.
    /// </remarks>
    public LiveRoomUpdate RemovePublisher(Guid clientId, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            return _publishers.Remove(clientId) ? ObserveAndProjectLocked(nowUtc) : LiveRoomUpdate.None;
        }
    }

    /// <summary>Takes everybody out, for another room, with the laps that were recorded here.</summary>
    internal (IReadOnlyList<LivePublisherState> Publishers, LapHistoryAccumulator Laps) TakeAll()
    {
        lock (_gate)
        {
            LivePublisherState[] all = [.. _publishers.Values];
            _publishers.Clear();
            return (all, _lapHistory);
        }
    }

    /// <summary>Lets in everybody from another room that turned out to be the same session.</summary>
    internal LiveRoomUpdate Join(IReadOnlyList<LivePublisherState> publishers, LapHistoryAccumulator laps, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            foreach (var state in publishers)
            {
                _publishers[state.Identity.ClientId] = state;
                _layoutLengthMeters ??= state.Session?.LayoutLengthMeters is > 0f and var length ? length : null;
                _newestStandingsAtUtc = state.StandingsReceivedAtUtc > _newestStandingsAtUtc ? state.StandingsReceivedAtUtc : _newestStandingsAtUtc;
            }

            _lastUpdatedAtUtc = nowUtc;
            return ObserveAndProjectLocked(nowUtc, _lapHistory.Add(laps));
        }
    }

    /// <summary>What each publisher sees, for those that have sent timing.</summary>
    internal IReadOnlyList<(LivePublisherIdentity Identity, SessionView View)> Views(DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            return [.. _publishers.Values.Where(state => state.Standings is not null).Select(state => (state.Identity, ViewOf(state, nowUtc)))];
        }
    }

    /// <summary>How many laps this room has the times of.</summary>
    internal int LapsRecorded
    {
        get
        {
            lock (_gate)
            {
                return _lapHistory.TimedLaps;
            }
        }
    }

    private static SessionView ViewOf(LivePublisherState state, DateTimeOffset nowUtc)
    {
        var standings = state.Standings!;
        var own = LocalDriverKeyFor(state, standings.LocalSimDriverId);
        Dictionary<string, double?> cars = [];
        foreach (var driver in standings.Drivers)
        {
            cars[KeyOf(driver)] = driver.TrackPositionFraction;
        }

        var age = nowUtc - state.StandingsReceivedAtUtc;
        var isCurrent = age <= CurrentFor;
        return new SessionView
        {
            Me = standings.Drivers.FirstOrDefault(driver => LiveTowerProjector.DriverKeyFor(driver) == own) is { } me ? KeyOf(me) : null,
            Cars = cars,
            Iteration = state.Session?.SessionIteration,
            SecondsRemaining = standings.SecondsRemaining is not { } seconds || !double.IsFinite(seconds) ? null
                : isCurrent ? seconds
                // The clock goes on while the driver is in a menu. Otherwise a race that starts again looks like the old one.
                : Math.Max(0, seconds - age.TotalSeconds),
            IsCurrent = isCurrent,
        };

        // A slot alone could be another driver in another session.
        static string KeyOf(DriverStanding driver) => string.IsNullOrEmpty(driver.SimDriverId)
            ? $"{LiveTowerProjector.DriverKeyFor(driver)} {driver.DisplayName}"
            : LiveTowerProjector.DriverKeyFor(driver);
    }

    /// <summary>Whether a driver key exists in this room and has a publisher supplying full-rate telemetry.</summary>
    public DriverFocusAvailability GetFocusAvailability(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_gate)
        {
            if (SelfDriverKeysLocked().Contains(driverKey))
            {
                return DriverFocusAvailability.Available;
            }

            bool known = SelectSnapshotLocked() is { } standings
                && standings.Drivers.Any(driver => LiveTowerProjector.DriverKeyFor(driver) == driverKey);

            return known ? DriverFocusAvailability.ObservedOnly : DriverFocusAvailability.UnknownDriver;
        }
    }

    /// <summary>Builds this room's entry in the room list.</summary>
    public LiveRoomSummary Summarize()
    {
        lock (_gate)
        {
            var publishers = _publishers.Values
                .Select(state => new LivePublisherSummary(
                    state.Identity.ClientId,
                    state.Identity.ClientName,
                    state.Session?.PlayerName,
                    state.Session?.LocalSimDriverId,
                    state.Identity.ConnectedAtUtc,
                    LiveCapabilityNames.From(state.Identity.Capabilities)))
                .OrderBy(publisher => publisher.ConnectedAtUtc)
                .ToArray();

            return new LiveRoomSummary(
                RoomId,
                Key.GameKey,
                Key.TrackName,
                Key.LayoutName,
                Key.SessionType,
                SelectSnapshotLocked()?.Drivers.Count ?? 0,
                publishers,
                _lastUpdatedAtUtc,
                Key.ReplayId is not null);
        }
    }

    /// <summary>Builds the current tower, for a viewer that has just subscribed.</summary>
    /// <remarks>
    /// Read-only, unlike the publisher-driven paths: a viewer's command must not be what advances
    /// lap history. If it were, the lap a viewer's subscription happened to observe would be
    /// recorded without ever being broadcast, and every other viewer would wait for the following
    /// lap to learn about it.
    /// </remarks>
    public TowerSnapshotMessage? Snapshot(DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            return ProjectLocked(nowUtc);
        }
    }

    /// <summary>
    /// What is true of the session itself, for a viewer that has just subscribed.
    /// </summary>
    /// <remarks>
    /// Read-only, like <see cref="Snapshot"/>, and deliberately not the change-detecting path: a
    /// viewer joining a race whose pit window opened ten minutes ago must be told it is open, and a
    /// method that only answered when something had just changed would tell them nothing at all.
    /// </remarks>
    public SessionStateMessage SessionState()
    {
        lock (_gate)
        {
            return BuildSessionStateLocked(SelectSourceLocked());
        }
    }

    /// <summary>Changes or reads the room and hands the result to viewers, one at a time.</summary>
    /// <remarks>
    /// Collectors and viewers are served at the same time. Without this an older message could be handed over
    /// after a newer one, and a session state would then stay, because a change is sent only once.
    /// <paramref name="send"/> must not wait, and not do the same for another room.
    /// </remarks>
    public void InOrder(Action send)
    {
        ArgumentNullException.ThrowIfNull(send);

        lock (_sending)
        {
            send();
        }
    }

    /// <summary>
    /// The completed laps this room has recorded for one driver, or <see langword="null"/> when it
    /// has never heard of them.
    /// </summary>
    /// <remarks>
    /// Answers a subscription immediately rather than leaving the viewer to wait for the next lap,
    /// which on a long circuit is minutes of an empty panel. A driver the room knows but who has
    /// completed nothing yields an empty history — that is a real answer, and distinct from the null
    /// that means "no such driver here".
    /// </remarks>
    public LapHistoryMessage? LapHistoryFor(string driverKey)
    {
        ArgumentNullException.ThrowIfNull(driverKey);

        lock (_gate)
        {
            // Either source is enough. The accumulator remembers a driver who has since dropped out
            // of the snapshot, and the snapshot names a driver who has not completed a lap yet.
            bool known = _lapHistory.Knows(driverKey)
                || (SelectSnapshotLocked() is { } standings
                    && standings.Drivers.Any(driver => LiveTowerProjector.DriverKeyFor(driver) == driverKey));

            if (!known)
            {
                return null;
            }

            var (laps, truncated) = _lapHistory.SnapshotFor(driverKey);
            return new LapHistoryMessage(RoomId, driverKey, laps, truncated);
        }
    }

    /// <summary>
    /// Feeds the lap accumulator from the selected snapshot, then projects the tower.
    /// </summary>
    /// <remarks>
    /// The selected snapshot rather than the frame that just arrived, deliberately: that is what
    /// makes the accumulator correct when <see cref="SelectSnapshotLocked"/> switches publishers
    /// mid-race, since both publishers describe the same drivers and recording is idempotent by lap
    /// number. Everything is built here, under the lock, and returned for the caller to broadcast
    /// outside it.
    /// </remarks>
    private LiveRoomUpdate ObserveAndProjectLocked(DateTimeOffset nowUtc, IReadOnlyList<string>? gainedLaps = null)
    {
        var source = SelectSourceLocked();
        var standings = source?.Standings;

        // Computed before the standings check, not after. A session announcement carries the lap
        // length and arrives before any standings frame does, so returning early on "no standings
        // yet" would hold the length back until the first snapshot — and, on a room whose publisher
        // went quiet before sending one, forever.
        var sessionState = TakeChangedSessionStateLocked(source);

        if (standings is null)
        {
            return new LiveRoomUpdate(null, [], sessionState);
        }

        _sourceId = source!.Identity.ClientId;
        _outdated = source.StandingsReceivedAtUtc < _shownAtUtc;
        _shownAtUtc = _outdated ? _shownAtUtc : source.StandingsReceivedAtUtc;
        _clock.Advance(standings, source.StandingsReceivedAtUtc);
        var changedDrivers = _lapHistory.Observe(standings);
        if (gainedLaps is { Count: > 0 })
        {
            changedDrivers = [.. gainedLaps.Union(changedDrivers)];
        }

        LapHistoryMessage[] histories;
        if (changedDrivers.Count == 0)
        {
            histories = [];
        }
        else
        {
            histories = new LapHistoryMessage[changedDrivers.Count];
            for (int i = 0; i < changedDrivers.Count; i++)
            {
                var (laps, truncated) = _lapHistory.SnapshotFor(changedDrivers[i]);
                histories[i] = new LapHistoryMessage(RoomId, changedDrivers[i], laps, truncated);
            }
        }

        return new LiveRoomUpdate(ProjectLocked(nowUtc), histories, sessionState);
    }

    private TowerSnapshotMessage? ProjectLocked(DateTimeOffset nowUtc)
    {
        var standings = SelectSnapshotLocked();
        if (standings is null)
        {
            return null;
        }

        return new TowerSnapshotMessage(
            RoomId,
            nowUtc,
            _clock.Seconds,
            LiveTowerProjector.Project(
                standings,
                SelfDriverKeysLocked(),
                _lapHistory.LastCompletedLapValidFor),
            // An older view may be from before a yellow, and would say that the track is clear again.
            _outdated || standings.Sectors.Count == 0
                ? null
                : [.. standings.Sectors.Select(sector => new TrackSectorState(sector.Start, sector.Yellow))]);
    }

    /// <summary>
    /// The current session state if it differs from what viewers were last sent, otherwise null.
    /// </summary>
    /// <remarks>
    /// Records what it returns, so a caller that drops the message would suppress the next real
    /// change. That is safe here and only here: every caller hands the result straight to the
    /// registry to broadcast, and a viewer that joins later is answered from
    /// <see cref="SessionState"/> rather than from this.
    /// </remarks>
    private SessionStateMessage? TakeChangedSessionStateLocked(LivePublisherState? source)
    {
        var current = BuildSessionStateLocked(source);

        if (current == _sessionState)
        {
            return null;
        }

        _sessionState = current;
        return current;
    }

    private SessionStateMessage BuildSessionStateLocked(LivePublisherState? source) => new(
        RoomId,
        _layoutLengthMeters,
        PitWindowLocked(source),
        source?.Standings?.RaceLength is { Exists: true } length ? ToRaceLengthState(length) : null);

    /// <summary>
    /// The window, and whether it is open from a publisher that can tell. The simulator says it about its own
    /// car until that has made its stop, and after that only that it has.
    /// </summary>
    private PitWindowState? PitWindowLocked(LivePublisherState? source)
    {
        var reports = _publishers.Values
            .Where(state => state.Standings?.PitWindow is { Exists: true })
            .OrderByDescending(state => state == source)
            .ThenByDescending(state => state.StandingsReceivedAtUtc)
            .ToArray();
        if (reports.Length == 0)
        {
            return null;
        }

        // Against the newest standings ever, or an old report would count again when a collector leaves.
        var oldestAllowed = _newestStandingsAtUtc - StandingsFreshFor;
        var telling = reports.FirstOrDefault(state => state.StandingsReceivedAtUtc >= oldestAllowed
            && state.Standings!.PitWindow!.Status is not PitWindowStatus.Completed);

        return ToPitWindowState(
            reports[0].Standings!.PitWindow!,
            telling?.Standings!.PitWindow!.Status ?? PitWindowStatus.Completed);
    }

    /// <summary>
    /// Converts a canonical race length into the browser's view of it.
    /// </summary>
    /// <remarks>
    /// Gated on <see cref="RaceLength.Exists"/> at the call site rather than sent regardless, so a
    /// unit with no matching figure never reaches a browser looking like a length. Mapped member by
    /// member for the reason <see cref="ToPitWindowState"/> gives — the two enums do not share a
    /// numbering and a cast between them would be a silent mislabel.
    /// </remarks>
    private static RaceLengthState ToRaceLengthState(RaceLength length) => new(
        length.Laps,
        length.DurationSeconds,
        length.Unit switch
        {
            RaceLengthUnit.Laps => RaceLengthUnitView.Laps,
            RaceLengthUnit.Time => RaceLengthUnitView.Time,
            _ => RaceLengthUnitView.Unknown,
        });

    /// <summary>
    /// Converts a canonical pit window into the browser's view of it.
    /// </summary>
    /// <remarks>
    /// The two enums are mapped member by member rather than cast across. They deliberately do not
    /// share a numbering — the canonical one mirrors RaceRoom's <c>-1</c>-based codes, the view one
    /// serializes as names — and a cast between them would be a silent off-by-one that renders a
    /// closed window as open.
    /// </remarks>
    private static PitWindowState ToPitWindowState(PitWindow window, PitWindowStatus status) => new(
        status switch
        {
            PitWindowStatus.Closed => PitWindowStatusView.Closed,
            // A car stands in its box during the window, so it is open.
            PitWindowStatus.Open or PitWindowStatus.Stopped => PitWindowStatusView.Open,
            _ => PitWindowStatusView.Unknown,
        },
        window.Start,
        window.End,
        window.Unit switch
        {
            PitWindowUnit.Laps => PitWindowUnitView.Laps,
            PitWindowUnit.Minutes => PitWindowUnitView.Minutes,
            _ => PitWindowUnitView.Unknown,
        });

    /// <summary>
    /// Picks the snapshot the tower is projected from.
    /// </summary>
    /// <remarks>
    /// The one with the most cars, so that nobody disappears from the tower, and the newest of those.
    /// Only among publishers that are keeping up: one whose driver is in a menu stays connected
    /// without sending standings, and its old view would otherwise win as soon as a car left. With
    /// nothing newer, the last standings stay. Timing is not combined from several publishers.
    /// </remarks>
    private SessionStandings? SelectSnapshotLocked() => SelectSourceLocked()?.Standings;

    private LivePublisherState? SelectSourceLocked()
    {
        var reporting = _publishers.Values.Where(state => state.Standings is not null).ToArray();
        if (reporting.Length == 0)
        {
            return null;
        }

        var newest = reporting.Max(state => state.StandingsReceivedAtUtc);
        var oldestAllowed = newest - StandingsFreshFor;

        return reporting
            .Where(state => state.StandingsReceivedAtUtc >= oldestAllowed)
            .OrderByDescending(state => state.Standings!.Drivers.Count)
            // Two that see equally much would otherwise take turns, and one is always a little behind the other.
            .ThenByDescending(state => state.Identity.ClientId == _sourceId
                && state.StandingsReceivedAtUtc >= newest - SourceKeptFor)
            .ThenByDescending(state => state.StandingsReceivedAtUtc)
            .First();
    }

    /// <summary>
    /// The driver keys whose own machine is publishing here — the rows that get a
    /// <see cref="LiveDataTier.Self"/> marking and a focus stream.
    /// </summary>
    private HashSet<string> SelfDriverKeysLocked()
    {
        HashSet<string> keys = [with(StringComparer.Ordinal)];
        foreach (var state in _publishers.Values)
        {
            if (LocalDriverKeyFor(state, frameSimDriverId: null) is { } key)
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    /// <summary>
    /// The tower row one publisher's rich telemetry belongs to, or <see langword="null"/> when
    /// nothing that publisher reports identifies its car.
    /// </summary>
    /// <param name="state">The publisher, whose session announcement carries the local identity.</param>
    /// <param name="frameSimDriverId">
    /// The identity on the frame being attached, where there is one. Preferred over the announced
    /// identity because a car frame is captured from the local car on every poll,
    /// whereas the announcement is the considered answer to "who am I" made once at session start —
    /// so a frame that names a driver is the more current of the two. Pass <see langword="null"/>
    /// when asking about the publisher rather than about a particular frame.
    /// </param>
    /// <remarks>
    /// The single place a publisher's local car becomes a driver key, so that the car frames and
    /// the <see cref="LiveDataTier.Self"/> marking cannot disagree about which row a publisher owns.
    /// </remarks>
    private static string? LocalDriverKeyFor(LivePublisherState state, string? frameSimDriverId)
    {
        var session = state.Session;

        return LiveTowerProjector.DriverKeyForLocalCar(
            string.IsNullOrEmpty(frameSimDriverId) ? session?.LocalSimDriverId : frameSimDriverId,
            session?.LocalSlotId,
            session?.PlayerName);
    }

    private CarFrameMessage ToMessage(string driverKey, LiveCarFrame frame) =>
        new(RoomId, driverKey, frame.CapturedAtUtc, frame.Rate, frame.Payload);
}

/// <summary>
/// Everything one applied publisher frame produces for viewers.
/// </summary>
/// <remarks>
/// A single return value rather than a room that pushes to viewers itself, because the room's whole
/// discipline is that nothing is sent from inside its lock. Both halves are built under the lock and
/// handed back for the registry to fan out afterwards, so a viewer's queue is never touched while a
/// publisher's frame is being applied.
/// </remarks>
/// <param name="Tower">The tower as it now stands, or <see langword="null"/> when no standings have arrived.</param>
/// <param name="LapHistories">
/// A full history for each driver whose lap count moved. Usually empty: standings arrive ten times a
/// second and a lap finishes about once a minute.
/// </param>
/// <param name="SessionState">
/// The session's own state, but <b>only when it has changed</b> — null on the overwhelming majority
/// of frames. A lap length is learned once and a pit window opens twice in a race, against standings
/// arriving ten times a second, so sending it unconditionally would turn a low-rate message into the
/// second-highest-rate one on the wire.
/// </param>
public readonly record struct LiveRoomUpdate(
    TowerSnapshotMessage? Tower,
    IReadOnlyList<LapHistoryMessage> LapHistories,
    SessionStateMessage? SessionState = null)
{
    /// <summary>Nothing to send — an unknown publisher, or a room with no standings yet.</summary>
    public static LiveRoomUpdate None => new(null, []);
}

/// <summary>Whether a driver can be focused, and if not, why.</summary>
public enum DriverFocusAvailability
{
    /// <summary>No such driver in this room.</summary>
    UnknownDriver,

    /// <summary>The driver is in the room, but nobody is publishing their machine's telemetry.</summary>
    ObservedOnly,

    /// <summary>Full-rate telemetry is being published for this driver.</summary>
    Available,
}

/// <summary>Who a publisher is, fixed for the life of its connection.</summary>
/// <param name="ClientId">Stable per installation, so a reconnect is recognised as the same publisher.</param>
/// <param name="ClientName">The human-readable label shown in the dashboard's client list.</param>
/// <param name="ClientVersion">The collector's version, for diagnosing a mixed-version fleet.</param>
/// <param name="ConnectedAtUtc">Server time the connection was established.</param>
/// <param name="Capabilities">
/// The connector's <see cref="RaceIntelligence.Core.Capabilities.SimCapabilities"/> bitmask, as
/// declared in the hello. Carried through to the dashboard so panels are chosen by what the
/// simulator can actually report rather than by which simulator it is.
/// </param>
/// <param name="ReplayId">Which replay it sends, or null for a session being driven now.</param>
public sealed record LivePublisherIdentity(
    Guid ClientId,
    string ClientName,
    string ClientVersion,
    DateTimeOffset ConnectedAtUtc,
    ulong Capabilities = 0,
    Guid? ReplayId = null);

/// <summary>What a room holds for one publisher. Guarded by the owning room's lock.</summary>
internal sealed class LivePublisherState(LivePublisherIdentity identity)
{
    public LivePublisherIdentity Identity { get; } = identity;

    /// <summary>The session this publisher announced, or null before its first announcement.</summary>
    public LiveSessionFrame? Session { get; set; }

    /// <summary>This publisher's most recent view of the field.</summary>
    public SessionStandings? Standings { get; set; }

    /// <summary>
    /// The last medium and slow frame this publisher sent, for a viewer that focuses mid-session.
    /// See <see cref="LiveRoom.LatestCarFramesFor"/>.
    /// </summary>
    public Dictionary<LiveRate, LiveCarFrame> LatestCar { get; } = [];

    /// <summary>
    /// Server time <see cref="Standings"/> arrived.
    /// </summary>
    /// <remarks>
    /// Deliberately not the frame's own <c>CapturedAtUtc</c>. Two gaming PCs have two unsynchronised
    /// wall clocks, so comparing one publisher's capture time against another's is meaningless —
    /// arrival is the only ordering the hub can trust across publishers.
    /// </remarks>
    public DateTimeOffset StandingsReceivedAtUtc { get; set; }
}
