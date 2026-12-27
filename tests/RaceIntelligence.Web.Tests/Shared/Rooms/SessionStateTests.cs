using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Shared.Viewers;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Rooms;

/// <summary>
/// Covers what the hub says about a session rather than about the cars in it: the lap length a
/// dashboard derives average speeds from, and the mandatory pit window a strategist reads.
/// </summary>
/// <remarks>
/// Both share one message and one discipline — it is sent when it <i>changes</i>, and answered in
/// full to anyone who asks. Standings arrive ten times a second and this changes twice in a race, so
/// getting that wrong turns a low-rate message into the second-busiest one on the wire; getting the
/// other half wrong leaves a viewer who joined mid-race never told the window is open.
/// </remarks>
public sealed class SessionStateTests
{
    /// <summary>Announces a room and returns everything a test needs to drive it.</summary>
    private static (LiveHubFixture Hub, LiveRoom Room, LivePublisherIdentity Identity, Guid RecordingId) Room()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "77");

        return (hub, room, identity, LiveDtoFactory.RecordingId);
    }

    /// <summary>Every session-state message a viewer has been handed, oldest first.</summary>
    private static List<SessionStateMessage> SessionStatesFor(LiveViewer viewer)
    {
        var received = new List<SessionStateMessage>();

        while (viewer.Queue.TryRead() is { } message)
        {
            if (message is SessionStateMessage state)
            {
                received.Add(state);
            }
        }

        return received;
    }

    /// <summary>
    /// The lap length is the whole reason an average speed is computable in the browser. It is
    /// announced with the session, so it must be known without waiting for a standings frame — a room
    /// whose publisher went quiet before sending one would otherwise never carry it.
    /// </summary>
    [Fact]
    public void The_layout_length_is_known_from_the_session_announcement_alone()
    {
        var (_, room, _, _) = Room();

        room.SessionState().LayoutLengthMeters.ShouldBe(7004f);
    }

    /// <summary>
    /// A lap does not stop being 7004 metres long when somebody closes their game. Losing the length
    /// on a disconnect would blank every average speed in the tower mid-race.
    /// </summary>
    [Fact]
    public void The_layout_length_survives_the_publisher_that_reported_it_disconnecting()
    {
        var (hub, room, identity, recordingId) = Room();
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(recordingId));

        hub.Rooms.RemovePublisher(identity);

        room.SessionState().LayoutLengthMeters.ShouldBe(7004f);
    }

    /// <summary>
    /// The property that keeps this a low-rate message. Ten standings frames a second must produce
    /// one session-state message, not ten.
    /// </summary>
    [Fact]
    public void An_unchanged_session_state_is_not_re_sent()
    {
        var (hub, room, identity, recordingId) = Room();
        var viewer = hub.AddViewer(room.RoomId);

        for (int i = 0; i < 10; i++)
        {
            hub.Rooms.ApplyStandings(
                identity,
                LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Closed));
        }

        // One, for the window arriving — not one per frame. The announcement's lap length changed
        // the state before this viewer existed, which is exactly why a viewer is answered from
        // `SessionState()` on subscribing rather than from the broadcast alone.
        SessionStatesFor(viewer).ShouldHaveSingleItem();
    }

    /// <summary>With the cars, because a yellow that is older than they are is dangerous.</summary>
    [Fact]
    public void A_yellow_sector_comes_with_the_timing()
    {
        var (hub, room, identity, recordingId) = Room();
        var viewer = hub.AddViewer(room.RoomId);

        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(recordingId) with
        {
            Sectors = [new LiveTrackSectorDto(0, false), new LiveTrackSectorDto(0.4f, true)],
        });

        var towers = new List<TowerSnapshotMessage>();
        while (viewer.Queue.TryRead() is { } message)
        {
            if (message is TowerSnapshotMessage tower)
            {
                towers.Add(tower);
            }
        }

        towers.ShouldHaveSingleItem().Sectors.ShouldBe([new TrackSectorState(0, false), new TrackSectorState(0.4f, true)]);
    }

    [Fact]
    public void The_view_that_is_left_when_a_collector_leaves_does_not_clear_its_yellow()
    {
        var (hub, room, remaining, _) = Room();
        var leaving = LiveDtoFactory.Identity();
        hub.AnnounceRoom(leaving, sharedWith: room);
        var viewer = hub.AddViewer(room.RoomId);

        IReadOnlyList<TrackSectorState>? Shown()
        {
            IReadOnlyList<TrackSectorState>? sectors = null;
            while (viewer.Queue.TryRead() is { } message)
            {
                sectors = message is TowerSnapshotMessage tower ? tower.Sectors : sectors;
            }

            return sectors;
        }

        void Report(LivePublisherIdentity from, bool yellow)
        {
            hub.Time.Advance(TimeSpan.FromSeconds(1));
            hub.Rooms.ApplyStandings(from, LiveDtoFactory.StandingsFrame() with
            {
                Sectors = [new LiveTrackSectorDto(0, yellow)],
            });
        }

        Report(remaining, yellow: false);
        Report(leaving, yellow: true);
        Shown().ShouldBe([new TrackSectorState(0, true)]);

        hub.Rooms.RemovePublisher(leaving);
        Shown().ShouldBeNull();

        Report(remaining, yellow: false);
        Shown().ShouldBe([new TrackSectorState(0, false)]);
    }

    /// <summary>The change everybody in the session is waiting for has to reach them.</summary>
    [Fact]
    public void A_window_opening_is_broadcast()
    {
        var (hub, room, identity, recordingId) = Room();
        hub.Rooms.ApplyStandings(
            identity,
            LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Closed));

        var viewer = hub.AddViewer(room.RoomId);

        hub.Rooms.ApplyStandings(
            identity,
            LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));

        var window = SessionStatesFor(viewer).ShouldHaveSingleItem().PitWindow.ShouldNotBeNull();
        window.Status.ShouldBe(PitWindowStatusView.Open);
        window.Start.ShouldBe(12);
        window.End.ShouldBe(20);
        window.Unit.ShouldBe(PitWindowUnitView.Laps);
    }

    /// <summary>Only a car that has yet to stop is told whether the window is open.</summary>
    [Theory]
    [InlineData(PitWindowStatus.Closed, PitWindowStatusView.Closed)]
    [InlineData(PitWindowStatus.Open, PitWindowStatusView.Open)]
    [InlineData(PitWindowStatus.Stopped, PitWindowStatusView.Open)]
    [InlineData(PitWindowStatus.Completed, PitWindowStatusView.Unknown)]
    public void A_car_that_has_made_its_stop_does_not_hide_the_window_from_the_others(
        PitWindowStatus other, PitWindowStatusView expected)
    {
        var (hub, room, stopped, recordingId) = Room();
        var waiting = LiveDtoFactory.Identity();
        hub.AnnounceRoom(waiting, sharedWith: room);
        var viewer = hub.AddViewer(room.RoomId);

        // Long enough apart that the room takes its timing from each of them in turn.
        for (int i = 0; i < 6; i++)
        {
            var (from, status) = i % 2 == 0 ? (waiting, other) : (stopped, PitWindowStatus.Completed);
            hub.Time.Advance(TimeSpan.FromSeconds(1));
            hub.Rooms.ApplyStandings(from, LiveDtoFactory.StandingsFrameWithWindow(recordingId, status));
            room.SessionState().PitWindow.ShouldNotBeNull().Status.ShouldBe(expected);
        }

        SessionStatesFor(viewer).ShouldHaveSingleItem();
    }

    /// <summary>One of them may see more cars and still know nothing of the window.</summary>
    [Theory]
    [InlineData(PitWindowStatus.Unavailable)]
    [InlineData(null)]
    public void A_collector_without_a_window_does_not_hide_that_of_another(PitWindowStatus? without)
    {
        var (hub, room, knowing, recordingId) = Room();
        var other = LiveDtoFactory.Identity();
        hub.AnnounceRoom(other, sharedWith: room);
        var nothing = without is { } status
            ? LiveDtoFactory.StandingsFrameWithWindow(recordingId, status)
            : LiveDtoFactory.StandingsFrame(recordingId);

        for (int i = 0; i < 4; i++)
        {
            hub.Time.Advance(TimeSpan.FromSeconds(1));
            hub.Rooms.ApplyStandings(
                knowing, LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));
            hub.Time.Advance(TimeSpan.FromSeconds(1));
            hub.Rooms.ApplyStandings(other, nothing);

            room.SessionState().PitWindow.ShouldNotBeNull().Status.ShouldBe(PitWindowStatusView.Open);
        }
    }

    [Fact]
    public void An_old_view_of_the_window_is_not_used_again_when_a_collector_leaves()
    {
        var (hub, room, leaving, recordingId) = Room();
        var paused = LiveDtoFactory.Identity();
        hub.AnnounceRoom(paused, sharedWith: room);
        hub.Rooms.ApplyStandings(
            paused, LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));
        hub.Time.Advance(LiveRoom.StandingsFreshFor + TimeSpan.FromSeconds(1));
        hub.Rooms.ApplyStandings(
            leaving, LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Completed));

        hub.Rooms.RemovePublisher(leaving);

        var window = room.SessionState().PitWindow.ShouldNotBeNull();
        (window.Status, window.Start).ShouldBe((PitWindowStatusView.Unknown, 12));

        hub.Rooms.ApplyStandings(
            paused, LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));
        room.SessionState().PitWindow.ShouldNotBeNull().Status.ShouldBe(PitWindowStatusView.Open);
    }

    /// <summary>A change is sent only once, so a viewer who got an older state last would keep it.</summary>
    [Fact]
    public async Task What_a_viewer_gets_last_is_how_it_is()
    {
        var (hub, room, first, recordingId) = Room();
        var second = LiveDtoFactory.Identity();
        hub.AnnounceRoom(second, sharedWith: room);
        var viewer = hub.AddViewer(room.RoomId);

        void Report(LivePublisherIdentity from, params PitWindowStatus[] statuses)
        {
            foreach (var status in statuses)
            {
                hub.Rooms.ApplyStandings(from, LiveDtoFactory.StandingsFrameWithWindow(recordingId, status) with
                {
                    Sectors = [new LiveTrackSectorDto(0, status is PitWindowStatus.Completed)],
                });
            }
        }

        var ct = TestContext.Current.CancellationToken;
        for (int round = 0; round < 10000; round++)
        {
            await Task.WhenAll(
                Task.Run(() => Report(first, PitWindowStatus.Closed, PitWindowStatus.Completed, PitWindowStatus.Closed, PitWindowStatus.Completed), ct),
                Task.Run(() => Report(second, PitWindowStatus.Open, PitWindowStatus.Closed, PitWindowStatus.Completed, PitWindowStatus.Open), ct));

            while (viewer.Queue.TryRead() is { } message)
            {
                if (message is SessionStateMessage state)
                {
                    state.ShouldBe(room.SessionState(), $"round {round}");
                }
                else if (message is TowerSnapshotMessage tower)
                {
                    tower.Sectors.ShouldBe(room.Snapshot(hub.Time.GetUtcNow())!.Sectors, $"round {round}");
                }
            }
        }
    }

    /// <summary>The page would throw away the state of the old room, and never get that of the new one.</summary>
    [Fact]
    public async Task A_viewer_who_changes_room_keeps_what_the_new_one_sent()
    {
        var (hub, room, identity, recordingId) = Room();
        var other = hub.AnnounceRoom(LiveDtoFactory.Identity(), track: "Monza");
        var viewer = hub.AddViewer();
        var ct = TestContext.Current.CancellationToken;

        // A thread of its own, which is known to be sending before the first change of room.
        var done = false;
        using var begun = new ManualResetEventSlim();
        var sending = Task.Factory.StartNew(
            () =>
            {
                for (int i = 0; !Volatile.Read(ref done); i++)
                {
                    var status = i % 2 == 0 ? PitWindowStatus.Open : PitWindowStatus.Closed;
                    hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrameWithWindow(recordingId, status));
                    begun.Set();
                }
            },
            ct,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        try
        {
            begun.Wait(TimeSpan.FromSeconds(30), ct).ShouldBeTrue();
            for (int round = 0; round < 100_000; round++)
            {
                viewer.WatchRoom(room.RoomId);
                Thread.SpinWait(round % 50);
                viewer.WatchRoom(other.RoomId);
                viewer.OfferSessionState(other.SessionState());
                Thread.SpinWait(50);
                var states = SessionStatesFor(viewer);
                if (states.Count != 1 || states[0].RoomId != other.RoomId)
                {
                    Assert.Fail($"Round {round}: {string.Join(", ", states)}");
                }
            }
        }
        finally
        {
            Volatile.Write(ref done, true);
            await sending;
        }
    }

    [Fact]
    public void A_session_that_ends_does_not_take_a_viewer_out_of_another()
    {
        var (hub, room, _, _) = Room();
        var other = hub.AnnounceRoom(LiveDtoFactory.Identity(), track: "Monza");
        var viewer = hub.AddViewer(other.RoomId);

        viewer.EndRoom(room.RoomId);
        viewer.RoomId.ShouldBe(other.RoomId);
        viewer.Queue.TryRead().ShouldBeNull();

        viewer.EndRoom(other.RoomId);
        viewer.RoomId.ShouldBeNull();
        viewer.Queue.TryRead().ShouldBeOfType<LiveErrorMessage>().Code.ShouldBe(LiveErrorCodes.RoomClosed);
    }

    /// <summary>The driver who has yet to stop is in a menu, and the window may have closed since.</summary>
    [Fact]
    public void An_old_view_of_the_window_is_not_used()
    {
        var (hub, room, stopped, recordingId) = Room();
        var paused = LiveDtoFactory.Identity();
        hub.AnnounceRoom(paused, sharedWith: room);
        hub.Rooms.ApplyStandings(
            paused, LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));

        hub.Time.Advance(LiveRoom.StandingsFreshFor + TimeSpan.FromSeconds(1));
        hub.Rooms.ApplyStandings(
            stopped, LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Completed));

        room.SessionState().PitWindow.ShouldNotBeNull().Status.ShouldBe(PitWindowStatusView.Unknown);
    }

    /// <summary>
    /// The case a change-only broadcast cannot serve on its own: the window opened ten minutes
    /// before this viewer arrived, so there is no change left for them to be told about.
    /// </summary>
    [Fact]
    public void A_viewer_joining_after_the_window_opened_is_still_told_it_is_open()
    {
        var (hub, room, identity, recordingId) = Room();
        hub.Rooms.ApplyStandings(
            identity,
            LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));

        room.SessionState().PitWindow.ShouldNotBeNull().Status.ShouldBe(PitWindowStatusView.Open);
    }

    /// <summary>
    /// Every practice session, and most races, have no mandatory stop. Those must produce no window
    /// at all rather than one the dashboard has to know to hide.
    /// </summary>
    [Theory]
    [InlineData(PitWindowStatus.Unavailable)]
    [InlineData(PitWindowStatus.Disabled)]
    public void A_session_with_no_mandatory_stop_carries_no_window(PitWindowStatus status)
    {
        var (hub, room, identity, recordingId) = Room();

        hub.Rooms.ApplyStandings(
            identity,
            LiveDtoFactory.StandingsFrameWithWindow(recordingId, status));

        room.SessionState().PitWindow.ShouldBeNull();
    }

    /// <summary>
    /// A viewer watching one room must never be handed another's session state — the banner shows no
    /// room id, so nothing on screen would give the mistake away.
    /// </summary>
    [Fact]
    public void A_viewer_watching_another_room_is_not_offered_this_ones_state()
    {
        var (hub, room, identity, recordingId) = Room();
        var other = hub.AnnounceRoom(LiveDtoFactory.Identity(), track: "Monza");
        var elsewhere = hub.AddViewer(other.RoomId);

        hub.Rooms.ApplyStandings(
            identity,
            LiveDtoFactory.StandingsFrameWithWindow(recordingId, PitWindowStatus.Open));

        other.ShouldNotBe(room);
        elsewhere.RoomId.ShouldBe(other.RoomId);
        SessionStatesFor(elsewhere).ShouldBeEmpty();
    }
}
