using System.Text;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Shared.Viewers;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Rooms;

/// <summary>
/// Covers how publishers are placed into rooms, how rooms end, and what viewers are told about it.
/// </summary>
public sealed class LiveRoomRegistryTests
{
    [Fact]
    public void A_session_announcement_opens_a_room()
    {
        var hub = new LiveHubFixture();

        hub.Rooms.Announce(LiveDtoFactory.Identity(), LiveDtoFactory.SessionFrame(track: "Spa"));

        var rooms = hub.Rooms.BuildRoomList().Rooms;
        rooms.ShouldHaveSingleItem().TrackName.ShouldBe("Spa");
    }

    /// <summary>
    /// A client going from qualifying into the race must stop counting as a publisher of the
    /// session it can no longer see.
    /// </summary>
    [Fact]
    public void A_publisher_changing_session_leaves_the_room_it_was_in()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();

        hub.Rooms.Announce(identity, LiveDtoFactory.SessionFrame(Guid.NewGuid(), sessionType: 2));
        hub.Rooms.Announce(identity, LiveDtoFactory.SessionFrame(Guid.NewGuid(), sessionType: 3));

        var rooms = hub.Rooms.BuildRoomList().Rooms;
        rooms.Count.ShouldBe(2);
        rooms.Where(room => room.Publishers.Count > 0).ShouldHaveSingleItem().SessionType.ShouldBe(3);
    }

    [Fact]
    public void Standings_reach_a_viewer_watching_the_room()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);
        var viewer = hub.AddViewer(room.RoomId);

        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 4));

        var tower = viewer.Queue.TryRead().ShouldBeOfType<TowerSnapshotMessage>();
        tower.Drivers.Count.ShouldBe(4);
    }

    [Fact]
    public void Standings_do_not_reach_a_viewer_watching_a_different_room()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        hub.AnnounceRoom(identity);
        var viewer = hub.AddViewer("some-other-room");

        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame());

        viewer.Queue.TryRead().ShouldBeNull();
    }

    /// <summary>
    /// A room is a session, and the announcement is what names one. There is nowhere to put a frame
    /// from a publisher that has not announced, and the collector re-announces on every connection,
    /// so the gap is one frame rather than a race.
    /// </summary>
    [Fact]
    public void Standings_from_a_publisher_that_never_announced_are_dropped()
    {
        var hub = new LiveHubFixture();
        var viewer = hub.AddViewer("anything");

        hub.Rooms.ApplyStandings(LiveDtoFactory.Identity(), LiveDtoFactory.StandingsFrame());

        hub.Rooms.Count.ShouldBe(0);
        viewer.Queue.TryRead().ShouldBeNull();
    }

    [Fact]
    public void A_local_car_frame_reaches_a_viewer_focused_on_that_driver()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "4242");
        var viewer = hub.AddViewer(room.RoomId, focusDriverKey: "4242");

        hub.Rooms.ApplyCar(identity, LiveDtoFactory.CarFrame());

        viewer.Queue.TryRead().ShouldBeOfType<CarFrameMessage>().DriverKey.ShouldBe("4242");
    }

    /// <summary>The hub does not know what is inside, so what comes out has to be what went in.</summary>
    [Fact]
    public void A_payload_crosses_the_hub_untouched()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "4242");
        var focused = hub.AddViewer(room.RoomId, focusDriverKey: "4242");
        var elsewhere = hub.AddViewer(room.RoomId, focusDriverKey: "9999");
        var frame = LiveDtoFactory.CarFrame(LiveRate.Slow, """{"sails":{"main":-1},"heel":null}""");

        hub.Rooms.ApplyCar(identity, frame);

        var message = focused.Queue.TryRead().ShouldBeOfType<CarFrameMessage>();
        message.Rate.ShouldBe(LiveRate.Slow);
        message.CapturedAtUtc.ShouldBe(frame.CapturedAtUtc);
        message.Payload.ToArray().ShouldBe(frame.Payload.ToArray());
        elsewhere.Queue.TryRead().ShouldBeNull();
    }

    /// <summary>
    /// Medium and slow frames arrive about once a second, so a viewer focusing a driver between two
    /// of them would otherwise look at empty panels, which read as "no damage" rather than "not
    /// known yet".
    /// </summary>
    [Fact]
    public void The_last_medium_and_slow_frames_are_kept_for_a_viewer_that_focuses_later()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "4242");

        foreach (var rate in Enum.GetValues<LiveRate>())
        {
            hub.Rooms.ApplyCar(identity, LiveDtoFactory.CarFrame(rate, """{"n":1}"""));
            hub.Rooms.ApplyCar(identity, LiveDtoFactory.CarFrame(rate, """{"n":2}"""));
        }

        var kept = room.LatestCarFramesFor("4242");
        kept.Select(frame => frame.Rate).ShouldBe([LiveRate.Medium, LiveRate.Slow], ignoreOrder: true);
        kept.Select(frame => Encoding.UTF8.GetString(frame.Payload.Span)).ShouldBe(["""{"n":2}""", """{"n":2}"""]);
        room.LatestCarFramesFor("9999").ShouldBeEmpty();
    }

    [Fact]
    public void A_driver_whose_machine_is_publishing_is_marked_self_in_the_tower()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity, localSimDriverId: "2");
        var viewer = hub.AddViewer(room.RoomId);

        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 3));

        var tower = viewer.Queue.TryRead().ShouldBeOfType<TowerSnapshotMessage>();
        tower.Drivers.Single(row => row.DriverKey == "2").Tier.ShouldBe(LiveDataTier.Self);
        tower.Drivers.Where(row => row.DriverKey != "2")
            .ShouldAllBe(row => row.Tier == LiveDataTier.Observed);
    }

    /// <summary>
    /// A room outliving its last publisher is what lets a collector whose socket dropped mid-race
    /// rejoin the room it was already in — viewers keep their subscription and never see the session
    /// flicker out of the list.
    /// </summary>
    [Fact]
    public void A_room_survives_losing_its_last_publisher()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);

        hub.Rooms.RemovePublisher(identity);

        hub.Rooms.FindByRoomId(room.RoomId).ShouldNotBeNull();
    }

    [Fact]
    public void A_reconnecting_publisher_rejoins_the_same_room_id()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);

        hub.Rooms.RemovePublisher(identity);
        hub.Time.Advance(TimeSpan.FromSeconds(10));
        hub.Rooms.Announce(identity, LiveDtoFactory.SessionFrame());

        hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem().RoomId.ShouldBe(room.RoomId);
    }

    [Fact]
    public void A_room_expires_once_nothing_has_been_published_for_long_enough()
    {
        var hub = new LiveHubFixture(roomExpiry: TimeSpan.FromSeconds(30));
        var identity = LiveDtoFactory.Identity();
        hub.AnnounceRoom(identity);
        hub.Rooms.RemovePublisher(identity);

        hub.Time.Advance(TimeSpan.FromSeconds(29));
        hub.Rooms.RemoveExpiredRooms().ShouldBe(0);

        hub.Time.Advance(TimeSpan.FromSeconds(2));
        hub.Rooms.RemoveExpiredRooms().ShouldBe(1);
        hub.Rooms.Count.ShouldBe(0);
    }

    /// <summary>Its driver was in a menu, where a collector sends nothing, and then the network was gone for a moment.</summary>
    [Fact]
    public void A_collector_that_was_quiet_gets_as_long_to_come_back_as_any_other()
    {
        var hub = new LiveHubFixture(roomExpiry: TimeSpan.FromSeconds(30));
        var identity = LiveDtoFactory.Identity();
        hub.AnnounceRoom(identity);
        hub.Time.Advance(TimeSpan.FromMinutes(5));

        hub.Rooms.RemovePublisher(identity);

        hub.Rooms.RemoveExpiredRooms().ShouldBe(0);
        hub.Time.Advance(TimeSpan.FromSeconds(31));
        hub.Rooms.RemoveExpiredRooms().ShouldBe(1);
    }

    /// <summary>
    /// A publisher connected but between sessions — sitting in a menu — is still a reason to keep
    /// the room. Expiring it under a live client would drop every viewer watching.
    /// </summary>
    [Fact]
    public void A_room_with_a_publisher_still_attached_never_expires()
    {
        var hub = new LiveHubFixture(roomExpiry: TimeSpan.FromSeconds(30));
        hub.AnnounceRoom(LiveDtoFactory.Identity());

        hub.Time.Advance(TimeSpan.FromHours(1));

        hub.Rooms.RemoveExpiredRooms().ShouldBe(0);
    }

    /// <summary>
    /// Without eviction a viewer sits on a room id that resolves to nothing, showing the last tower
    /// it received as though the race were still running.
    /// </summary>
    [Fact]
    public void An_expiring_room_returns_its_viewers_to_the_room_list()
    {
        var hub = new LiveHubFixture(roomExpiry: TimeSpan.FromSeconds(30));
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);
        var viewer = hub.AddViewer(room.RoomId);
        hub.Rooms.RemovePublisher(identity);

        hub.Time.Advance(TimeSpan.FromSeconds(31));
        hub.Rooms.RemoveExpiredRooms();

        viewer.RoomId.ShouldBeNull();
        viewer.Queue.TryRead().ShouldBeOfType<LiveErrorMessage>().Code.ShouldBe(LiveErrorCodes.RoomClosed);
    }

    /// <summary>
    /// A session is announced before its first standings, so without this the list would go on saying
    /// that it has no cars and last sent something when it began.
    /// </summary>
    [Fact]
    public void The_room_list_keeps_up_with_a_session_that_nobody_joins_or_leaves()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        hub.AnnounceRoom(identity);
        var viewer = hub.AddViewer();
        while (viewer.Queue.TryRead() is not null)
        {
        }

        hub.Time.Advance(TimeSpan.FromSeconds(5));
        hub.Rooms.ApplyStandings(
            identity,
            LiveDtoFactory.StandingsFrameOf(LiveDtoFactory.RecordingId, LiveDtoFactory.Driver(simDriverId: "77")));
        hub.Rooms.RemoveExpiredRooms().ShouldBe(0);

        var room = viewer.Queue.TryRead().ShouldBeOfType<RoomListMessage>().Rooms.ShouldHaveSingleItem();
        room.DriverCount.ShouldBe(1);
        room.LastUpdatedAtUtc.ShouldBe(hub.Time.GetUtcNow());
    }

    [Fact]
    public void The_room_list_reaches_every_viewer_when_a_session_starts()
    {
        var hub = new LiveHubFixture();
        var watching = hub.AddViewer("some-other-room");

        hub.Rooms.Announce(LiveDtoFactory.Identity(), LiveDtoFactory.SessionFrame());

        // Unfiltered on purpose: the room list is also the "a session just started" notification,
        // so a viewer already deep in another room still wants it.
        watching.Queue.TryRead().ShouldBeOfType<RoomListMessage>();
    }

    [Fact]
    public void The_room_list_reports_the_driver_count_and_the_publishing_client()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity(clientName: "Mark's PC");
        hub.AnnounceRoom(identity, localSimDriverId: "4242");

        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame(driverCount: 12));

        var room = hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem();
        room.DriverCount.ShouldBe(12);

        var publisher = room.Publishers.ShouldHaveSingleItem();
        publisher.ClientName.ShouldBe("Mark's PC");
        publisher.SimDriverId.ShouldBe("4242");
        publisher.DriverName.ShouldBe("Mark");
    }

    /// <summary>
    /// The more complete view is what the tower is projected from, so nobody disappears when a second
    /// client joins with a partial roster.
    /// </summary>
    [Fact]
    public void With_two_publishers_the_more_complete_view_drives_the_tower()
    {
        var hub = new LiveHubFixture();
        var full = LiveDtoFactory.Identity();
        var partial = LiveDtoFactory.Identity();

        var room = hub.AnnounceRoom(full);
        hub.AnnounceRoom(partial, sharedWith: room);

        hub.Rooms.ApplyStandings(full, LiveDtoFactory.StandingsFrame(driverCount: 20));

        // Arrives later, and would win on freshness alone — but it can see only half the field.
        hub.Time.Advance(TimeSpan.FromSeconds(1));
        hub.Rooms.ApplyStandings(partial, LiveDtoFactory.StandingsFrame(driverCount: 10));

        room.Snapshot(hub.Time.GetUtcNow()).ShouldNotBeNull().Drivers.Count.ShouldBe(20);
    }

    /// <summary>With five collectors in a race, viewers would otherwise get the same tower fifty times a second.</summary>
    [Fact]
    public void Viewers_get_a_tower_only_when_the_collector_it_comes_from_sends_one()
    {
        var hub = new LiveHubFixture();
        var shown = LiveDtoFactory.Identity();
        var other = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(shown);
        hub.AnnounceRoom(other, sharedWith: room);
        hub.Rooms.ApplyStandings(shown, LiveDtoFactory.StandingsFrame(driverCount: 20));
        var viewer = hub.AddViewer(room.RoomId);

        hub.Rooms.ApplyStandings(other, LiveDtoFactory.StandingsFrame(driverCount: 10));
        viewer.Queue.TryRead().ShouldBeNull();

        hub.Rooms.ApplyStandings(shown, LiveDtoFactory.StandingsFrame(driverCount: 20));
        viewer.Queue.TryRead().ShouldBeOfType<TowerSnapshotMessage>().Drivers.Count.ShouldBe(20);
    }

    /// <summary>Read before that, the last frame could be older than one that the viewer was not offered yet.</summary>
    [Fact]
    public void A_viewer_already_gets_new_frames_when_the_last_one_is_read()
    {
        var viewer = new LiveViewer();
        bool? wasFocused = null;

        viewer.Focus("77", () =>
        {
            wasFocused = viewer.IsFocused("77");
            return [];
        });

        wasFocused.ShouldBe(true);
    }

    /// <summary>A lost connection is not the end of the race. The pit window and the length of it must not go blank.</summary>
    [Fact]
    public void Viewers_keep_what_they_have_while_the_only_collector_is_away()
    {
        var hub = new LiveHubFixture();
        var identity = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(identity);
        hub.Rooms.ApplyStandings(identity, LiveDtoFactory.StandingsFrame() with
        {
            PitWindow = new LivePitWindowDto((int)PitWindowStatus.Open, 10, 20, (int)PitWindowUnit.Laps),
            RaceLength = new LiveRaceLengthDto(30, null, (int)RaceLengthUnit.Laps),
        });
        var before = room.SessionState();
        before.PitWindow.ShouldNotBeNull();
        before.RaceLength.ShouldNotBeNull();
        var viewer = hub.AddViewer(room.RoomId);

        hub.Rooms.RemovePublisher(identity);
        room.SessionState().ShouldBe(before, "somebody who opens the page now must see the same");
        hub.AnnounceRoom(identity).ShouldBe(room);

        var sent = new List<LiveViewMessage>();
        while (viewer.Queue.TryRead() is { } message)
        {
            sent.Add(message);
        }

        sent.ShouldHaveSingleItem().ShouldBeOfType<RoomListMessage>();
    }

    /// <summary>
    /// A collector sends no standings while its driver is in a menu, but it stays connected. If a car
    /// then leaves the session, the old view is the one with the most cars.
    /// </summary>
    [Fact]
    public void A_paused_publishers_old_standings_do_not_freeze_the_tower()
    {
        var hub = new LiveHubFixture();
        var paused = LiveDtoFactory.Identity();
        var driving = LiveDtoFactory.Identity();
        var room = hub.AnnounceRoom(paused);
        hub.AnnounceRoom(driving, sharedWith: room);
        hub.Rooms.ApplyStandings(paused, LiveDtoFactory.StandingsFrame(driverCount: 20));
        var viewer = hub.AddViewer(room.RoomId);

        hub.Time.Advance(LiveRoom.StandingsFreshFor + TimeSpan.FromSeconds(1));
        hub.Rooms.ApplyStandings(driving, LiveDtoFactory.StandingsFrame(driverCount: 19));

        viewer.Queue.TryRead().ShouldBeOfType<TowerSnapshotMessage>().Drivers.Count.ShouldBe(19);
    }

    /// <summary>Old standings are still better than none, for as long as the room exists.</summary>
    [Fact]
    public void A_lone_publishers_standings_stay_while_it_is_paused()
    {
        var hub = new LiveHubFixture();
        var paused = LiveDtoFactory.Identity();
        hub.AnnounceRoom(paused);
        hub.Rooms.ApplyStandings(paused, LiveDtoFactory.StandingsFrame(driverCount: 20));

        hub.Time.Advance(TimeSpan.FromMinutes(5));

        hub.Rooms.BuildRoomList().Rooms.ShouldHaveSingleItem().DriverCount.ShouldBe(20);
    }
}
