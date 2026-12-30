using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Mapping;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Rooms;

/// <summary>Whether everybody who is in the same session ends up in one room, and nobody else.</summary>
public sealed class SameSessionTests
{
    private readonly LiveHubFixture _hub = new();

    /// <summary>Somebody at the wheel, on the server with <paramref name="others"/>.</summary>
    private sealed class Driver(LiveHubFixture hub, string id, params string[] others)
    {
        public LivePublisherIdentity Identity { get; private set; } = LiveDtoFactory.Identity(clientName: $"PC of {id}");

        public Guid Session { get; private set; } = Guid.NewGuid();

        public string[] Others { get; set; } = others;

        public double SecondsRemaining { get; set; } = 600;

        public int Laps { get; set; }

        public LiveRoom Room => hub.Rooms.BuildRooms(hub.Time.GetUtcNow()).All
            .Where(room => room.Publishers.Any(publisher => publisher.ClientId == Identity.ClientId))
            .Select(room => hub.Rooms.FindByRoomId(room.RoomId)!).ShouldHaveSingleItem();

        public Driver Announce(int? iteration = 1)
        {
            hub.Rooms.Announce(Identity, LiveDtoFactory.SessionFrame(Session, simDriverId: id, sessionIteration: iteration));
            return this;
        }

        public Driver See(double clock = 42)
        {
            hub.Rooms.ApplyStandings(Identity, LiveDtoFactory.StandingsFrameOf(
                Session, [.. Others.Prepend(id).Select(driver => LiveDtoFactory.Driver(driver, completedLaps: Laps, previousLapTime: TimeSpan.FromSeconds(90)) with { TrackPositionFraction = 0.5f })]) with
            {
                SecondsRemaining = SecondsRemaining,
                SimulationTime = clock,
            });
            return this;
        }

        public void LoseConnection() => hub.Rooms.RemovePublisher(Identity);

        /// <summary>The same collector on a new connection.</summary>
        public Driver Reconnect()
        {
            Identity = Identity with { ConnectedAtUtc = hub.Time.GetUtcNow(), Connection = LiveDtoFactory.Identity().Connection };
            return Announce();
        }

        public Driver StartAgain(double secondsRemaining)
        {
            (Session, SecondsRemaining) = (Guid.NewGuid(), secondsRemaining);
            return Announce();
        }
    }

    private void Wait(double seconds) => _hub.Time.Advance(TimeSpan.FromSeconds(seconds));

    private int RoomsWithSomebody => _hub.Copies.List!.Rooms.Count(room => room.Publishers.Count > 0);

    [Fact]
    public void Two_who_see_each_other_get_one_room()
    {
        var anna = new Driver(_hub, "anna", "bo", "cy").Announce();
        var bo = new Driver(_hub, "bo", "anna", "cy").Announce();

        anna.See();
        bo.See();

        bo.Room.ShouldBe(anna.Room);
        _hub.Rooms.Count.ShouldBe(1);
        anna.Room.Snapshot(_hub.Time.GetUtcNow())!.Drivers.Where(row => row.Tier is LiveDataTier.Self)
            .Select(row => row.DriverKey).ShouldBe(["anna", "bo"], ignoreOrder: true);
    }

    [Fact]
    public void One_room_has_the_recordings_of_everybody_also_of_who_has_left()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce();
        var bo = new Driver(_hub, "bo", "anna").Announce();
        var before = anna.Session;
        anna.StartAgain(600);
        anna.See();
        bo.See();
        var together = anna.Room;

        anna.LoseConnection();
        bo.LoseConnection();
        anna.Reconnect();

        together.Summarize().RecordingIds.ShouldBe([anna.Session, bo.Session], ignoreOrder: true);
        together.Summarize().RecordingIds.ShouldNotContain(before);
    }

    [Fact]
    public void Two_servers_on_the_same_track_get_a_room_each()
    {
        Driver[] here = [new Driver(_hub, "anna", "bo"), new Driver(_hub, "bo", "anna")];
        Driver[] there = [new Driver(_hub, "di", "ed"), new Driver(_hub, "ed", "di")];

        foreach (var driver in here.Concat(there))
        {
            driver.Announce();
        }

        for (var second = 0; second < 5; second++, Wait(1))
        {
            foreach (var driver in here.Concat(there))
            {
                driver.See();
            }
        }

        here[1].Room.ShouldBe(here[0].Room);
        there[1].Room.ShouldBe(there[0].Room);
        there[0].Room.ShouldNotBe(here[0].Room);
    }

    [Fact]
    public void Somebody_who_joins_the_lobby_later_gets_into_the_room_as_soon_as_everybody_sees_it()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce().See();
        var bo = new Driver(_hub, "bo", "anna").Announce().See();
        Wait(60);
        anna.See();
        var cy = new Driver(_hub, "cy", "anna", "bo").Announce().See();
        RoomsWithSomebody.ShouldBe(2);

        (anna.Others, bo.Others) = (["bo", "cy"], ["anna", "cy"]);
        anna.See();
        bo.See();
        Wait(1);
        cy.See();
        anna.See();
        bo.See();
        cy.Room.ShouldBe(anna.Room);
    }

    [Fact]
    public void Nobody_joins_a_room_with_somebody_who_would_have_to_see_them()
    {
        var anna = new Driver(_hub, "anna", "bo", "cy").Announce();
        var bo = new Driver(_hub, "bo", "anna").Announce();
        anna.See();
        bo.See();
        var cy = new Driver(_hub, "cy", "anna", "bo").Announce();

        cy.See();

        cy.Room.ShouldNotBe(anna.Room);
    }

    [Fact]
    public void Somebody_joins_a_friend_who_is_in_a_menu()
    {
        var anna = new Driver(_hub, "anna", "cy").Announce().See();
        Wait(300);
        var bo = new Driver(_hub, "bo", "anna", "cy") { SecondsRemaining = 300 }.Announce().See();

        bo.Room.ShouldBe(anna.Room);
    }

    [Fact]
    public void A_race_that_starts_again_is_another_one_for_a_friend_who_is_still_in_a_menu()
    {
        var anna = new Driver(_hub, "anna", "bo") { SecondsRemaining = 300 }.Announce().See();
        Wait(290);
        var bo = new Driver(_hub, "bo", "anna") { SecondsRemaining = 304 }.Announce().See();

        bo.Room.ShouldNotBe(anna.Room);
    }

    /// <summary>The clock stops at zero, and the race goes on until the leader has finished the lap.</summary>
    [Fact]
    public void Somebody_joins_a_friend_in_a_menu_when_the_time_is_up()
    {
        var anna = new Driver(_hub, "anna", "bo") { SecondsRemaining = 20 }.Announce().See();
        Wait(60);
        var bo = new Driver(_hub, "bo", "anna") { SecondsRemaining = 0 }.Announce().See();

        bo.Room.ShouldBe(anna.Room);
    }

    [Fact]
    public void Everybody_finds_their_room_again_when_all_connections_are_lost()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce();
        var bo = new Driver(_hub, "bo", "anna").Announce();
        anna.See();
        bo.See();
        var room = anna.Room;
        var viewer = _hub.AddViewer(room.RoomId);

        anna.LoseConnection();
        bo.LoseConnection();
        Wait(20);

        bo.Reconnect().Room.ShouldBe(room);
        anna.Reconnect().Room.ShouldBe(room);
        viewer.RoomId.ShouldBe(room.RoomId);
    }

    /// <summary>The hub may notice the end of the old connection only after the new one is there.</summary>
    [Fact]
    public void The_end_of_an_old_connection_does_not_remove_the_new_one()
    {
        var anna = new Driver(_hub, "anna").Announce().See();
        var old = anna.Identity;
        anna.Reconnect();

        _hub.Rooms.RemovePublisher(old);

        anna.See().Room.Snapshot(_hub.Time.GetUtcNow()).ShouldNotBeNull();
        anna.Room.HasPublishers.ShouldBeTrue();
    }

    /// <summary>What it had still buffered can come after the new connection has begun, also about the session before.</summary>
    [Fact]
    public void An_old_connection_changes_nothing_any_more()
    {
        var anna = new Driver(_hub, "anna").Announce();
        var (old, before) = (anna.Identity, anna.Session);
        Wait(1);
        anna.Reconnect().StartAgain(600);
        Wait(2);
        var room = anna.Room;

        _hub.Rooms.Announce(old, LiveDtoFactory.SessionFrame(before, simDriverId: "anna"));
        _hub.Rooms.ApplyStandings(old, LiveDtoFactory.StandingsFrameOf(anna.Session, LiveDtoFactory.Driver("anna")));
        _hub.Rooms.RemovePublisher(old);

        anna.Room.ShouldBe(room);
        room.HasTiming.ShouldBeFalse();
        anna.See();
        room.HasTiming.ShouldBeTrue();
    }

    [Fact]
    public void The_telemetry_of_the_session_before_is_not_shown_in_this_one()
    {
        var anna = new Driver(_hub, "anna").Announce();
        var before = anna.Session;
        anna.StartAgain(600).See();
        var room = _hub.Copies.List!.Rooms.Single(open => open.Publishers.Count > 0);

        _hub.Rooms.ApplyCar(anna.Identity, LiveDtoFactory.CarFrame(rate: LiveRate.Slow) with { RecordingId = before });
        _hub.Rooms.FindByRoomId(room.RoomId)!.LatestSlowFrameFor("anna").ShouldBeNull();

        _hub.Rooms.ApplyCar(anna.Identity, LiveDtoFactory.CarFrame(rate: LiveRate.Slow) with { RecordingId = anna.Session });
        _hub.Rooms.FindByRoomId(room.RoomId)!.LatestSlowFrameFor("anna").ShouldNotBeNull();
    }

    [Fact]
    public void A_goodbye_to_the_session_before_changes_nothing()
    {
        var anna = new Driver(_hub, "anna").Announce();
        var before = anna.Session;
        anna.StartAgain(600);
        Wait(2);

        _hub.Rooms.LeaveSession(anna.Identity, before);
        anna.Room.HasPublishers.ShouldBeTrue();

        _hub.Rooms.LeaveSession(anna.Identity, anna.Session);
        RoomsWithSomebody.ShouldBe(0);
    }

    /// <summary>One game notices it a moment before the other, and until then sees the old race.</summary>
    [Fact]
    public void A_race_that_is_started_again_gets_a_room_of_its_own()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce();
        var bo = new Driver(_hub, "bo", "anna").Announce();
        anna.See();
        bo.See();
        var before = anna.Room;
        Wait(1);

        anna.StartAgain(1200).See();
        bo.See();
        anna.Room.ShouldNotBe(before);
        bo.Room.ShouldBe(before);

        Wait(1);
        bo.StartAgain(1199).See();
        anna.SecondsRemaining = 1199;
        anna.See();
        bo.Room.ShouldBe(anna.Room);
        bo.Room.ShouldNotBe(before);
    }

    [Fact]
    public void Timing_of_the_session_before_is_not_used_for_this_one()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce();
        var late = LiveDtoFactory.StandingsFrameOf(anna.Session, LiveDtoFactory.Driver("anna"));
        anna.StartAgain(600);
        Wait(2);

        _hub.Rooms.ApplyStandings(anna.Identity, late);

        anna.Room.HasTiming.ShouldBeFalse();
    }

    [Fact]
    public void Viewers_go_along_when_two_rooms_become_one_and_the_one_with_more_laps_stays()
    {
        // Anna has been in a menu, so her older room has nothing to show.
        var anna = new Driver(_hub, "anna").Announce().See();
        Wait(2);
        var bo = new Driver(_hub, "bo").Announce().See();
        for (bo.Laps = 1; bo.Laps < 5; bo.Laps++)
        {
            bo.See();
        }

        var (gone, stays) = (anna.Room, bo.Room);
        var viewer = _hub.AddViewer(gone.RoomId, focusDriverKey: "anna");
        var staying = _hub.AddViewer(stays.RoomId);

        (anna.Others, bo.Others, anna.Laps) = (["bo"], ["anna"], 5);
        anna.See();
        Wait(1.5);
        bo.See();
        anna.See();

        _hub.Rooms.FindByRoomId(gone.RoomId).ShouldBeNull();
        anna.Room.ShouldBe(stays);
        staying.RoomId.ShouldBe(stays.RoomId);
        viewer.RoomId.ShouldBeNull();
        LiveViewMessage? moved = null;
        while (moved is not RoomMovedMessage && viewer.Queue.TryRead() is { } message)
        {
            moved = message;
        }

        moved.ShouldBe(new RoomMovedMessage(gone.RoomId, stays.RoomId));
    }

    /// <summary>Each room counts from when it first saw the session, so the older one is ahead.</summary>
    [Fact]
    public void Telemetry_keeps_its_age_when_two_rooms_become_one()
    {
        var anna = new Driver(_hub, "anna").Announce().See(clock: 0);
        Wait(30);
        anna.See(clock: 30);
        var bo = new Driver(_hub, "bo").Announce().See(clock: 0);
        for (bo.Laps = 1; bo.Laps < 5; bo.Laps++)
        {
            bo.See(clock: 0);
        }

        _hub.Rooms.ApplyCar(anna.Identity, LiveDtoFactory.CarFrame(LiveRate.Slow) with { RecordingId = anna.Session });
        anna.Room.LatestSlowFrameFor("anna")!.SessionSeconds.ShouldBe(30);

        (anna.Others, bo.Others, anna.Laps) = (["bo"], ["anna"], 5);
        for (var i = 1; i <= 20; i++)
        {
            Wait(0.1);
            bo.See(clock: i * 0.1);
            anna.See(clock: 30 + i * 0.1);
        }

        anna.Room.ShouldBe(bo.Room);
        var age = anna.Room.Snapshot(_hub.Time.GetUtcNow())!.SessionSeconds - anna.Room.LatestSlowFrameFor("anna")!.SessionSeconds;
        age.ShouldBe(2, 0.15);
    }

    /// <summary>Anna has the most laps and is in a menu, so her room stays and has been behind for a while.</summary>
    [Fact]
    public void Telemetry_that_has_just_come_is_new_also_in_a_room_that_was_behind()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce();
        for (anna.Laps = 1; anna.Laps < 5; anna.Laps++)
        {
            anna.See();
        }

        var stays = anna.Room;
        Wait(20);
        var bo = new Driver(_hub, "bo", "cy") { SecondsRemaining = 580 }.Announce().See(clock: 0);
        _hub.Rooms.ApplyCar(bo.Identity, LiveDtoFactory.CarFrame(LiveRate.Slow) with { RecordingId = bo.Session });
        bo.Room.ShouldNotBe(stays);

        (bo.Others, bo.Laps) = (["anna"], 5);
        Wait(1.5);
        bo.See(clock: 1.5);

        bo.Room.ShouldBe(stays);
        var age = stays.Snapshot(_hub.Time.GetUtcNow())!.SessionSeconds - stays.LatestSlowFrameFor("bo")!.SessionSeconds;
        age.ShouldBe(1.5, 0.1);
    }

    /// <summary>Bo is in a menu and has sent nothing for a while, and it is Anna's room that stays.</summary>
    [Fact]
    public void Telemetry_from_a_room_that_was_behind_is_as_old_as_the_silence()
    {
        var bo = new Driver(_hub, "bo", "anna").Announce().See(clock: 0);
        _hub.Rooms.ApplyCar(bo.Identity, LiveDtoFactory.CarFrame(LiveRate.Slow) with { RecordingId = bo.Session });
        Wait(20);
        var anna = new Driver(_hub, "anna", "cy") { SecondsRemaining = 580 }.Announce().See(clock: 0);
        for (anna.Laps = 1; anna.Laps < 5; anna.Laps++)
        {
            anna.See(clock: 0);
        }

        bo.Room.ShouldNotBe(anna.Room);
        var stays = anna.Room;
        anna.Others = ["bo"];
        Wait(1.5);
        anna.See(clock: 1.5);

        bo.Room.ShouldBe(stays);
        var age = stays.Snapshot(_hub.Time.GetUtcNow())!.SessionSeconds - stays.LatestSlowFrameFor("bo")!.SessionSeconds;
        age.ShouldBe(21.5, 0.1);
    }

    /// <summary>Anna was away for the third lap, and Bo came in the second.</summary>
    [Fact]
    public void Laps_that_only_one_of_two_rooms_has_are_kept_when_they_become_one()
    {
        var anna = new Driver(_hub, "anna", "cy").Announce().See();
        anna.Laps = 1;
        anna.See();
        anna.Laps = 2;
        anna.See();
        Wait(5);
        var bo = new Driver(_hub, "bo", "cy") { Laps = 2 }.Announce().See();
        foreach (var lap in (int[])[3, 4, 5])
        {
            bo.Laps = lap;
            bo.See();
        }

        (anna.Others, bo.Others, anna.Laps) = (["bo", "cy"], ["anna", "cy"], 5);
        var viewer = _hub.AddViewer(bo.Room.RoomId);
        viewer.SubscribeLapHistory("cy");
        Wait(1.5);
        bo.See();
        anna.See();

        anna.Room.ShouldBe(bo.Room);
        var laps = anna.Room.LapHistoryFor("cy")!.Laps;
        laps.Select(lap => (lap.LapNumber, lap.LapTimeMs)).ShouldBe([(1, 90_000), (2, 90_000), (3, 90_000), (4, 90_000), (5, 90_000)]);
    }

    [Fact]
    public void A_lap_that_two_have_seen_gets_what_only_one_of_them_knows()
    {
        var timed = LapsOfCy(new(1), new(2, Seconds: 90, Sectors: [30, null, 90]));
        var judged = LapsOfCy(new(1, IsValid: false), new(2, Sectors: [null, 60, 90]));

        timed.Add(judged).ShouldBe(["cy"]);

        var lap = timed.SnapshotFor("cy").Laps.ShouldHaveSingleItem();
        (lap.LapNumber, lap.LapTimeMs, lap.Valid).ShouldBe((2, 90_000, false));
        lap.SectorMs.ShouldBe([30_000, 60_000, 90_000]);
        timed.Add(judged).ShouldBeEmpty();
    }

    /// <summary>One saw the car first before the line and the other after it.</summary>
    [Fact]
    public void The_first_lap_that_one_of_two_rooms_saw_the_end_of_is_not_skipped()
    {
        foreach (var (stays, goes) in ((int, int)[])[(4, 5), (5, 4)])
        {
            var laps = LapsOfCy(new Seen(stays));
            laps.Add(LapsOfCy(new Seen(goes)));

            laps.Observe(Standings(new(5, Seconds: 90)), default);

            laps.SnapshotFor("cy").Laps.Select(lap => (lap.LapNumber, lap.LapTimeMs)).ShouldBe([(5, 90_000)]);
        }
    }

    private sealed record Seen(int Completed, double? Seconds = null, bool? IsValid = null, params double?[] Sectors);

    private static LapHistoryAccumulator LapsOfCy(params Seen[] seen)
    {
        var laps = new LapHistoryAccumulator();
        foreach (var moment in seen)
        {
            laps.Observe(Standings(moment), default);
        }

        return laps;
    }

    private static SessionStandings Standings(Seen seen) => LiveStandingsContractMapper.ToCore(LiveDtoFactory.StandingsFrameOf(
        Guid.NewGuid(),
        LiveDtoFactory.Driver(
            "cy",
            completedLaps: seen.Completed,
            previousLapTime: Time(seen.Seconds),
            previousSectorTimes: [.. seen.Sectors.Select(Time)],
            currentLapValid: seen.IsValid)));

    private static TimeSpan? Time(double? seconds) => seconds is { } value ? TimeSpan.FromSeconds(value) : null;

    /// <summary>Bo came in the fifth lap, so his room only counts from there on. The time of that lap is in the next timing.</summary>
    [Fact]
    public void A_lap_that_ends_while_two_rooms_become_one_is_not_lost()
    {
        var anna = new Driver(_hub, "anna", "cy").Announce().See();
        foreach (var lap in (int[])[1, 2])
        {
            anna.Laps = lap;
            anna.See();
        }

        Wait(5);
        var bo = new Driver(_hub, "bo", "anna", "cy") { Laps = 5 }.Announce().See();
        (anna.Others, anna.Laps) = (["bo", "cy"], 2);
        Wait(1.5);
        anna.See();
        bo.See();
        bo.Room.ShouldBe(anna.Room);

        Wait(5);
        bo.See();

        bo.Room.LapHistoryFor("cy")!.Laps.Select(lap => (lap.LapNumber, lap.LapTimeMs))
            .ShouldBe([(1, 90_000), (2, 90_000), (3, null), (4, null), (5, 90_000)]);
    }

    /// <summary>From a bookmark, or a browser that was offline when the rooms became one.</summary>
    [Fact]
    public async Task The_address_of_a_room_that_is_gone_leads_to_the_one_it_became_part_of()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce();
        var first = anna.Room;
        Wait(0.1);
        var bo = new Driver(_hub, "bo", "anna");
        var second = _hub.Rooms.Announce(bo.Identity, LiveDtoFactory.SessionFrame(bo.Session, simDriverId: "bo"))!;
        anna.See();
        bo.See();
        var socket = new FakeLiveSocket();
        socket.PushCommand(new WatchRoomCommand(second.RoomId));

        // A browser that comes back says all it was watching at once, and can't know yet that the room is gone.
        socket.PushCommand(new FocusDriverCommand("anna"));
        socket.PushCommand(new SubscribeLapHistoryCommand("anna"));

        // Then it goes there. When that is answered, so is all of the above.
        socket.PushCommand(new WatchRoomCommand(first.RoomId));

        var running = _hub.CreateViewerSession().RunAsync(socket, TestContext.Current.CancellationToken);
        var messages = await socket.CollectUntilAsync(message => message is TowerSnapshotMessage);
        socket.PushClose();
        await running;

        messages.AddRange(socket.DrainViewMessages());
        messages.OfType<RoomMovedMessage>().ShouldHaveSingleItem().ShouldBe(new RoomMovedMessage(second.RoomId, first.RoomId));
        messages.OfType<LiveErrorMessage>().ShouldBeEmpty();
    }

    [Fact]
    public void A_room_is_not_on_the_list_while_it_may_still_become_part_of_another_one()
    {
        new Driver(_hub, "anna", "bo").Announce().See();
        var other = new Driver(_hub, "di").Announce();
        _hub.Copies.List!.Rooms.ShouldHaveSingleItem();

        other.See();
        _hub.Copies.List!.Rooms.Count.ShouldBe(2);

        // One that never sends timing is shown all the same.
        new Driver(_hub, "ed").Announce();
        _hub.Copies.List!.Rooms.Count.ShouldBe(2);
        Wait(2);
        _hub.Rooms.RemoveExpiredRooms();
        _hub.Copies.List!.Rooms.Count.ShouldBe(3);
    }

    [Fact]
    public void A_replay_stays_by_itself()
    {
        var anna = new Driver(_hub, "anna", "bo").Announce().See();
        var replay = LiveDtoFactory.Identity() with { ReplayId = Guid.NewGuid() };
        var session = LiveDtoFactory.SessionFrame(simDriverId: "bo");
        var room = _hub.Rooms.Announce(replay, session)!;

        for (var i = 0; i < 3; i++, Wait(1))
        {
            _hub.Rooms.ApplyStandings(replay, LiveDtoFactory.StandingsFrameOf(session.RecordingId, LiveDtoFactory.Driver("anna"), LiveDtoFactory.Driver("bo")));
            anna.See();
        }

        anna.Room.ShouldNotBe(room);
        _hub.Rooms.Count.ShouldBe(2);
    }

    [Fact]
    public void Everybody_in_a_replay_is_in_one_room_and_the_timing_goes_on_when_one_leaves()
    {
        var replay = Guid.NewGuid();
        var (one, two) = (LiveDtoFactory.Identity() with { ReplayId = replay }, LiveDtoFactory.Identity() with { ReplayId = replay });
        var first = LiveDtoFactory.SessionFrame(simDriverId: "anna");
        var second = LiveDtoFactory.SessionFrame(simDriverId: "bo");
        var room = _hub.Rooms.Announce(one, first)!;
        _hub.Rooms.Announce(two, second).ShouldBe(room);

        See(one, first);
        See(two, second);
        room.WithTelemetry().ShouldBe(["anna", "bo"], ignoreOrder: true);

        _hub.Rooms.LeaveSession(one, first.RecordingId);
        See(two, second);
        room.WithTelemetry().ShouldBe(["bo"]);
        room.Snapshot(_hub.Time.GetUtcNow()).ShouldNotBeNull().Drivers.Count.ShouldBe(2);
        _hub.Rooms.Count.ShouldBe(1);

        void See(LivePublisherIdentity identity, LiveSessionFrame session) => _hub.Rooms.ApplyStandings(
            identity, LiveDtoFactory.StandingsFrameOf(session.RecordingId, LiveDtoFactory.Driver("anna"), LiveDtoFactory.Driver("bo")));
    }

    /// <summary>Collectors, viewers and the clean-up are all served at the same time.</summary>
    [Fact]
    public async Task Nothing_waits_for_ever_while_rooms_come_together()
    {
        var ct = TestContext.Current.CancellationToken;
        for (var round = 0; round < 300; round++)
        {
            var hub = new LiveHubFixture();
            var drivers = (string[])["anna", "bo", "cy", "di"];
            var all = drivers.Select(id => new Driver(hub, id, [.. drivers.Where(other => other != id)])).ToArray();
            var viewer = hub.AddViewer();
            var work = all.Select(driver => Task.Run(() =>
            {
                driver.Announce();
                for (var i = 0; i < 5; i++)
                {
                    driver.See();
                    hub.Time.Advance(TimeSpan.FromSeconds(0.3));
                }
            }, ct)).Append(Task.Run(() =>
            {
                foreach (var room in hub.Copies.List!.Rooms)
                {
                    hub.Copies.Watch(viewer, room.RoomId);
                    hub.Rooms.RemoveExpiredRooms();
                }
            }, ct));
            await Task.WhenAll(work).WaitAsync(TimeSpan.FromSeconds(20), ct);

            hub.Time.Advance(TimeSpan.FromSeconds(1));
            for (var i = 0; i < 2; i++, hub.Time.Advance(TimeSpan.FromSeconds(1)))
            {
                foreach (var driver in all)
                {
                    driver.See();
                }
            }

            hub.Copies.List!.Rooms.ShouldHaveSingleItem().Publishers.Count.ShouldBe(4);
        }
    }
}
