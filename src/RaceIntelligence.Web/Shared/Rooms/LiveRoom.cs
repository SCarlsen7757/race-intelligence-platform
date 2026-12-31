using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Mapping;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Publishers;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// One live session, and everyone publishing into it.
/// </summary>
/// <remarks>
/// Only <see cref="LiveRoomRegistry"/> uses a room, one thing at a time, so it needs no lock of its own. A room says
/// what has changed and sends nothing itself.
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

    /// <summary>
    /// How much later the same timing came to be sent again, and not only to have been longer on its way. A replay that is
    /// paused sends it every second.
    /// </summary>
    private static readonly TimeSpan SentAgainAfter = TimeSpan.FromMilliseconds(500);

    /// <summary>How long a publisher keeps the timing without an update, while another sees as much.</summary>
    private static readonly TimeSpan SourceKeptFor = TimeSpan.FromMilliseconds(500);

    private readonly Dictionary<Guid, LivePublisherState> _publishers = [];
    private readonly LapHistoryAccumulator _lapHistory;

    /// <summary>Kept when a collector leaves, because the stored session is looked for when everybody has.</summary>
    private readonly List<Guid> _recordingIds = [];
    private readonly SessionClock _clock;

    /// <summary>The publisher viewers are getting the timing from.</summary>
    private Guid? _sourceId;
    private DateTimeOffset _shownAtUtc;

    /// <summary>The view is from before the last one, because the collector that sent that has left.</summary>
    private bool _outdated;

    private DateTimeOffset _lastUpdatedAtUtc;
    private DateTimeOffset _publisherLeftAtUtc;

    /// <summary>For how old the timing is. The time of day can be set, and that would make it old or new.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>What the last tower was made from. Only something else is worth another one.</summary>
    private SessionStandings? _shown;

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

    /// <summary>When the cars sent what the keeper before this one had of them.</summary>
    private readonly IReadOnlyList<SavedCar> _savedCars = [];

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
    /// <param name="timeProvider">Tells how much time has passed.</param>
    public LiveRoom(string roomId, RoomKey key, DateTimeOffset createdAtUtc, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(roomId);

        _timeProvider = timeProvider;
        RoomId = roomId;
        Key = key;
        _clock = new SessionClock(sharedTime: key.ReplayId is not null);
        _lapHistory = new LapHistoryAccumulator();
        CreatedAtUtc = createdAtUtc;
        _lastUpdatedAtUtc = createdAtUtc;
    }

    /// <summary>Goes on with a room that another hub was the keeper of. Nobody is in it until the hubs have said who is connected.</summary>
    /// <param name="saved">What that hub saved.</param>
    /// <param name="keptUntilUtc">Until when it is kept without anybody.</param>
    /// <param name="timeProvider">Tells how much time has passed.</param>
    internal LiveRoom(SavedRoom saved, DateTimeOffset keptUntilUtc, TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        RoomId = saved.RoomId;
        Key = saved.Key;
        CreatedAtUtc = saved.CreatedAtUtc;
        KeptUntilUtc = keptUntilUtc;
        _lastUpdatedAtUtc = saved.LastUpdatedAtUtc;
        _newestStandingsAtUtc = saved.NewestStandingsAtUtc;
        _shownAtUtc = saved.ShownAtUtc;
        _layoutLengthMeters = saved.LayoutLengthMeters;
        _recordingIds.AddRange(saved.RecordingIds);
        _sessionState = saved.SessionState;
        _clock = new SessionClock(saved.Clock, sharedTime: saved.Key.ReplayId is not null);
        _lapHistory = new LapHistoryAccumulator(saved.Laps);
        _savedCars = saved.Cars;
    }

    /// <param name="sessions">Who was here with which session.</param>
    internal SavedRoom ToSaved(IReadOnlyList<SavedSession> sessions) => new(
        RoomId, Key, CreatedAtUtc, _lastUpdatedAtUtc, _newestStandingsAtUtc, _shownAtUtc, _layoutLengthMeters, [.. _recordingIds], sessions, _sessionState, _clock.ToSaved(), _lapHistory.ToSaved(),
        [
            .. _publishers.Values.Where(state => state.LatestSlow is not null).Select(state => new SavedCar(
                state.Identity.ClientId, state.LatestSlow!.RecordingId, state.LatestSlow.CapturedAtUtc, state.LatestSlowAt)),
            // Their hub hasn't said yet that they are connected, and this keeper can go before that.
            .. _savedCars.Where(car => _publishers.GetValueOrDefault(car.ClientId)?.LatestSlow is null),
        ]);

    /// <summary>
    /// Until when the room is kept, also when nobody is in it. After a change of keeper, collectors of the hub that is gone
    /// need longer to come back than after a short loss of connection.
    /// </summary>
    internal DateTimeOffset KeptUntilUtc { get; }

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
    public DateTimeOffset LastUpdatedAtUtc => _lastUpdatedAtUtc;

    /// <summary>
    /// Since when nothing has come in and nobody was connected. Not the last update alone: a collector sends nothing
    /// while its driver is in a menu, and when it then loses its connection it needs time to come back.
    /// </summary>
    public DateTimeOffset AbandonedSinceUtc => Later(_publisherLeftAtUtc, _lastUpdatedAtUtc);

    /// <summary>Whether any publisher is currently connected.</summary>
    public bool HasPublishers => _publishers.Count > 0;

    /// <summary>Whether any timing has been shown since this hub is the keeper.</summary>
    public bool HasTiming => _shown is not null;

    /// <summary>
    /// Adds or updates a publisher's session announcement.
    /// </summary>
    /// <returns>What viewers should now be sent. Empty if no standings have arrived yet.</returns>
    public LiveRoomUpdate Announce(LivePublisherIdentity identity, LiveSessionFrame frame, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(frame);

        // What it saw of another session, or before it was away, says nothing about this one.
        if (!_publishers.TryGetValue(identity.ClientId, out var state)
            || state.Identity != identity
            || state.Session?.RecordingId != frame.RecordingId)
        {
            state = new LivePublisherState(identity);
            _publishers[identity.ClientId] = state;
        }

        state.Session = frame;
        _lastUpdatedAtUtc = nowUtc;
        AddRecordings([frame.RecordingId]);

        // Kept only when the frame actually carries one. A publisher whose simulator does not
        // report lap length must not erase a length another publisher already supplied.
        if (LengthOf(frame) is { } length)
        {
            _layoutLengthMeters = length;
        }

        return ObserveAndProject(nowUtc);
    }

    /// <summary>
    /// Applies a standings snapshot from a publisher.
    /// </summary>
    /// <param name="identity">Who sent it.</param>
    /// <param name="frame">What it sent.</param>
    /// <param name="age">How long ago it came to the hub that the publisher is connected to.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>What viewers should now be sent. Null if it is not for this room, see <see cref="PublisherOf"/>.</returns>
    public LiveRoomUpdate? ApplyStandings(LivePublisherIdentity identity, LiveStandingsFrame frame, TimeSpan age, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (PublisherOf(identity, frame.RecordingId) is not { } state)
        {
            return null;
        }

        var receivedAtUtc = nowUtc - age;
        state.Standings = LiveStandingsContractMapper.ToCore(frame);
        state.StandingsReceivedAtUtc = receivedAtUtc;
        (state.StandingsAge, state.StandingsAgeAt) = (age, _timeProvider.GetTimestamp());
        _newestStandingsAtUtc = Later(receivedAtUtc, _newestStandingsAtUtc);
        _lastUpdatedAtUtc = Later(receivedAtUtc, _lastUpdatedAtUtc);

        // Each collector sends the timing ten times a second, and viewers get that of one of them.
        return ObserveAndProject(nowUtc, onlyNew: true);
    }

    /// <summary>
    /// Turns a publisher's car frame into the message for the row it belongs to.
    /// </summary>
    /// <returns>What viewers of the car should be sent. Null if it is not for this room, see <see cref="PublisherOf"/>.</returns>
    public CarFrameMessage? ApplyCar(LivePublisherIdentity identity, LiveCarFrame frame, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (PublisherOf(identity, frame.RecordingId) is not { } state)
        {
            return null;
        }

        var sessionSeconds = _clock.Seconds;

        // Fast frames are not kept: the next one arrives before anybody could ask for it.
        if (frame.Rate is LiveRate.Slow)
        {
            // A keeper that takes over gets the last one again, and it can be old by then.
            var saved = _savedCars.FirstOrDefault(car =>
                (car.ClientId, car.RecordingId, car.CapturedAtUtc) == (identity.ClientId, frame.RecordingId, frame.CapturedAtUtc));
            sessionSeconds = saved?.SessionSeconds ?? sessionSeconds;
            (state.LatestSlow, state.LatestSlowAt) = (frame, sessionSeconds);
        }

        _lastUpdatedAtUtc = nowUtc;
        return ToMessage(state.Session!.SimDriverId, frame, sessionSeconds);
    }

    /// <summary>
    /// Whether this is not what the publisher last sent. For what its hub sends a second time, which is never older. Not by
    /// which time is later, because the clock of a gaming PC can be set back.
    /// </summary>
    /// <remarks>
    /// A replay that is paused sends the same again every second, to say that it is still there. Then it is news when it
    /// came to the hub later than what is here.
    /// </remarks>
    internal bool IsNews(LivePublisherIdentity identity, LiveStandingsFrame frame, TimeSpan age) =>
        PublisherOf(identity, frame.RecordingId) is { } state
        && (state.Standings?.CapturedAtUtc != frame.CapturedAtUtc || AgeOf(state) - age > SentAgainAfter);

    /// <summary>How long ago the latest timing of a publisher came.</summary>
    private TimeSpan AgeOf(LivePublisherState state) => state.StandingsAge + _timeProvider.GetElapsedTime(state.StandingsAgeAt);

    /// <inheritdoc cref="IsNews(LivePublisherIdentity, LiveStandingsFrame, TimeSpan)"/>
    internal bool IsNews(LivePublisherIdentity identity, LiveCarFrame frame) =>
        PublisherOf(identity, frame.RecordingId) is { } state && state.LatestSlow?.CapturedAtUtc != frame.CapturedAtUtc;

    /// <summary>
    /// Who a frame is from. Null for one from a connection that was replaced or of the session before, which can
    /// both still be on their way, and for somebody who has gone to another room.
    /// </summary>
    private LivePublisherState? PublisherOf(LivePublisherIdentity identity, Guid recordingId) =>
        _publishers.TryGetValue(identity.ClientId, out var state)
        && state.Identity == identity
        && state.Session?.RecordingId == recordingId
            ? state
            : null;

    /// <summary>Removes a publisher, returning the tower without it.</summary>
    /// <remarks>
    /// The room itself survives losing its last publisher, and is swept later by
    /// <see cref="KeeperService"/> instead. That grace period is what lets a collector whose
    /// socket dropped mid-race rejoin the room it was already in, keeping the room id — and so
    /// every viewer's subscription — intact across a reconnect.
    /// </remarks>
    public LiveRoomUpdate RemovePublisher(Guid clientId, DateTimeOffset nowUtc)
    {
        if (!_publishers.Remove(clientId))
        {
            return LiveRoomUpdate.None;
        }

        _publisherLeftAtUtc = nowUtc;
        return ObserveAndProject(nowUtc);
    }

    /// <summary>RaceRoom's own "unknown" is a non-positive value rather than an absent one.</summary>
    private static float? LengthOf(LiveSessionFrame frame) =>
        frame.LayoutLengthMeters is > 0f and var length && float.IsFinite(length) ? length : null;

    private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one > other ? one : other;

    private void AddRecordings(IEnumerable<Guid> recordingIds) => _recordingIds.AddRange(recordingIds.Except(_recordingIds));

    /// <summary>Takes everybody out, for another room, with what was recorded here.</summary>
    internal LiveRoomContents TakeAll()
    {
        LivePublisherState[] all = [.. _publishers.Values];
        _publishers.Clear();
        return new LiveRoomContents(all, _lapHistory, [.. _recordingIds], _clock.Seconds, _clock.LastAtUtc);
    }

    /// <summary>Lets in everybody from another room that turned out to be the same session.</summary>
    internal LiveRoomUpdate Join(LiveRoomContents other, DateTimeOffset nowUtc)
    {
        // Each room counts from when it first saw the session, and one of them can have heard nothing for a while.
        var ahead = _clock.Seconds - other.SessionSeconds - (_clock.LastAtUtc - other.LastAtUtc).TotalSeconds;
        foreach (var state in other.Publishers)
        {
            state.LatestSlowAt += ahead;
            _publishers[state.Identity.ClientId] = state;
            _layoutLengthMeters ??= state.Session is { } session ? LengthOf(session) : null;
            _newestStandingsAtUtc = Later(state.StandingsReceivedAtUtc, _newestStandingsAtUtc);
        }

        _lastUpdatedAtUtc = nowUtc;
        AddRecordings(other.RecordingIds);
        return ObserveAndProject(nowUtc, _lapHistory.Add(other.Laps));
    }

    /// <summary>What each publisher sees, for those that have sent timing.</summary>
    internal IReadOnlyList<(LivePublisherIdentity Identity, SessionView View)> Views(DateTimeOffset nowUtc)
    {
        return [.. _publishers.Values.Where(state => state.Standings is not null).Select(state => (state.Identity, ViewOf(state, nowUtc)))];
    }

    /// <summary>How many laps this room has the times of.</summary>
    internal int LapsRecorded => _lapHistory.TimedLaps;

    private static SessionView ViewOf(LivePublisherState state, DateTimeOffset nowUtc)
    {
        var standings = state.Standings!;
        var own = state.Session?.SimDriverId;
        var cars = standings.Drivers.ToDictionary(driver => driver.SimDriverId, driver => (double?)driver.TrackPositionFraction);

        var age = nowUtc - state.StandingsReceivedAtUtc;
        var isCurrent = age <= CurrentFor;
        return new SessionView
        {
            Me = own is not null && cars.ContainsKey(own) ? own : null,
            Cars = cars,
            Iteration = state.Session?.SessionIteration,
            SecondsRemaining = standings.SecondsRemaining is not { } seconds ? null
                : isCurrent ? seconds
                // The clock goes on while the driver is in a menu. Otherwise a race that starts again looks like the old one.
                : Math.Max(0, seconds - age.TotalSeconds),
            IsCurrent = isCurrent,
        };
    }

    /// <summary>Builds this room's entry in the room list.</summary>
    public LiveRoomSummary Summarize()
    {
        var publishers = _publishers.Values
            .Select(state => new LivePublisherSummary(
                state.Identity.ClientId,
                state.Identity.ClientName,
                state.Session?.PlayerName,
                state.Session?.SimDriverId,
                state.Identity.ConnectedAtUtc))
            .OrderBy(publisher => publisher.ConnectedAtUtc)
            .ToArray();

        return new LiveRoomSummary(
            RoomId,
            Key.GameKey,
            Key.TrackName,
            Key.LayoutName,
            _publishers.Values.Select(state => state.Session?.SimLayoutId).FirstOrDefault(id => id is not null),
            Key.SessionType,
            SelectSnapshot()?.Drivers.Count ?? 0,
            publishers,
            _lastUpdatedAtUtc,
            Key.ReplayId is null ? [.. _recordingIds] : [],
            Key.ReplayId is not null);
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
        return Project(nowUtc);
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
        return BuildSessionState(SelectSource());
    }

    /// <summary>All that a hub has to know about this room.</summary>
    internal RoomContents Contents(DateTimeOffset nowUtc) => new(
        SessionState(),
        Snapshot(nowUtc),
        [.. SelfDriverKeys()],
        [.. _lapHistory.Drivers.Select(ToLapHistory)],
        [
            .. _publishers.Values.Where(state => state.LatestSlow is not null)
                .Select(state => ToMessage(state.Session!.SimDriverId, state.LatestSlow!, state.LatestSlowAt)).DistinctBy(car => car.DriverKey),
        ]);

    private LapHistoryMessage ToLapHistory(string driverKey)
    {
        var (laps, truncated) = _lapHistory.SnapshotFor(driverKey);
        return new LapHistoryMessage(RoomId, driverKey, laps, truncated);
    }

    /// <summary>
    /// Feeds the lap accumulator from the selected snapshot, then projects the tower.
    /// </summary>
    /// <remarks>
    /// The selected snapshot rather than the frame that just arrived, deliberately: that is what
    /// makes the accumulator correct when <see cref="SelectSnapshot"/> switches publishers
    /// mid-race, since both publishers describe the same drivers and recording is idempotent by lap
    /// number. Everything is built here, and returned for the caller to send.
    /// </remarks>
    private LiveRoomUpdate ObserveAndProject(DateTimeOffset nowUtc, IReadOnlyList<string>? gainedLaps = null, bool onlyNew = false)
    {
        var source = SelectSource();
        var standings = source?.Standings;

        // Computed before the standings check, not after. A session announcement carries the lap
        // length and arrives before any standings frame does, so returning early on "no standings
        // yet" would hold the length back until the first snapshot — and, on a room whose publisher
        // went quiet before sending one, forever.
        var sessionState = TakeChangedSessionState(source);

        if (standings is null)
        {
            return new LiveRoomUpdate(null, [], sessionState);
        }

        if (onlyNew && ReferenceEquals(standings, _shown))
        {
            // It came from another collector than the one that viewers get the timing from.
            return new LiveRoomUpdate(null, [], sessionState);
        }

        _shown = standings;
        _sourceId = source!.Identity.ClientId;
        _outdated = source.StandingsReceivedAtUtc < _shownAtUtc;
        _shownAtUtc = _outdated ? _shownAtUtc : source.StandingsReceivedAtUtc;
        _clock.Advance(standings, source.StandingsReceivedAtUtc);
        var changedDrivers = _lapHistory.Observe(standings, source.StandingsReceivedAtUtc);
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
                histories[i] = ToLapHistory(changedDrivers[i]);
            }
        }

        return new LiveRoomUpdate(Project(nowUtc), histories, sessionState);
    }

    private TowerSnapshotMessage? Project(DateTimeOffset nowUtc)
    {
        if (SelectSource() is not { Standings: { } standings } source)
        {
            return null;
        }

        return new TowerSnapshotMessage(
            RoomId,
            nowUtc,
            _clock.Seconds,
            AgeOf(source).TotalSeconds,
            LiveTowerProjector.Project(
                standings,
                SelfDriverKeys(),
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
    private SessionStateMessage? TakeChangedSessionState(LivePublisherState? source)
    {
        var current = BuildSessionState(source);

        if (current == _sessionState)
        {
            return null;
        }

        _sessionState = current;
        return current;
    }

    private SessionStateMessage BuildSessionState(LivePublisherState? source)
    {
        // While the only collector is away, and until it has sent its first timing again, it is still the same race.
        if (source is null && _sessionState is { } last)
        {
            return last with { LayoutLengthMeters = _layoutLengthMeters };
        }

        return new SessionStateMessage(
            RoomId,
            _layoutLengthMeters,
            PitWindow(source),
            source?.Standings?.RaceLength is { Exists: true } length ? ToRaceLengthState(length) : null);
    }

    /// <summary>
    /// The window, and whether it is open from a publisher that can tell. The simulator says it about its own
    /// car until that has made its stop, and after that only that it has.
    /// </summary>
    private PitWindowState? PitWindow(LivePublisherState? source)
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
    private SessionStandings? SelectSnapshot() => SelectSource()?.Standings;

    private LivePublisherState? SelectSource()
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
    private HashSet<string> SelfDriverKeys()
    {
        HashSet<string> keys = [with(StringComparer.Ordinal)];
        foreach (var state in _publishers.Values)
        {
            if (state.Session is { } session)
            {
                keys.Add(session.SimDriverId);
            }
        }

        return keys;
    }

    private CarFrameMessage ToMessage(string driverKey, LiveCarFrame frame, double sessionSeconds) =>
        new(RoomId, driverKey, frame.CapturedAtUtc, sessionSeconds, frame.Rate, frame.Payload);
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
/// <param name="Tower">The tower as it now stands, or <see langword="null"/> when there is nothing new in it.</param>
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

/// <summary>What a room hands over to the one that it becomes part of.</summary>
internal sealed record LiveRoomContents(
    IReadOnlyList<LivePublisherState> Publishers,
    LapHistoryAccumulator Laps,
    IReadOnlyList<Guid> RecordingIds,
    double SessionSeconds,
    DateTimeOffset LastAtUtc);

/// <summary>What a room holds for one publisher.</summary>
internal sealed class LivePublisherState(LivePublisherIdentity identity)
{
    public LivePublisherIdentity Identity { get; } = identity;

    /// <summary>The session this publisher announced, or null before its first announcement.</summary>
    public LiveSessionFrame? Session { get; set; }

    /// <summary>This publisher's most recent view of the field.</summary>
    public SessionStandings? Standings { get; set; }

    /// <summary>
    /// The last slow frame this publisher sent, for a viewer that focuses mid-session.
    /// See <see cref="RoomContents.Slow"/>.
    /// </summary>
    public LiveCarFrame? LatestSlow { get; set; }

    /// <summary>When that came, on the clock of the room.</summary>
    public double LatestSlowAt { get; set; }

    /// <summary>
    /// Server time <see cref="Standings"/> arrived.
    /// </summary>
    /// <remarks>
    /// Deliberately not the frame's own <c>CapturedAtUtc</c>. Two gaming PCs have two unsynchronised
    /// wall clocks, so comparing one publisher's capture time against another's is meaningless —
    /// arrival is the only ordering the hub can trust across publishers.
    /// </remarks>
    public DateTimeOffset StandingsReceivedAtUtc { get; set; }

    /// <summary>How old they were at <see cref="StandingsAgeAt"/>.</summary>
    public TimeSpan StandingsAge { get; set; }

    /// <summary>A timestamp of the hub, which goes on evenly when its time of day is set.</summary>
    public long StandingsAgeAt { get; set; }
}
