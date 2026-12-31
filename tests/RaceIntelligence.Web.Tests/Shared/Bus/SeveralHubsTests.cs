using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Shared.Viewers;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Bus;

/// <summary>Two hubs with one keeper. Whoever watches sees the same, whichever hub they or the collectors are connected to.</summary>
public sealed class SeveralHubsTests
{
    private readonly TestLiveBus _bus = new();
    private readonly SettableTime _time = new(DateTimeOffset.Parse("2026-08-16T12:00:00Z", null));
    private LiveRoomRegistry _rooms;
    private LiveKeeper _keeper;
    private readonly Hub _a;
    private readonly Hub _b;

    public SeveralHubsTests()
    {
        (_rooms, _keeper) = NewKeeper();
        _a = new Hub(_bus, _time);
        _b = new Hub(_bus, _time);
        Report();
    }

    private (LiveRoomRegistry, LiveKeeper) NewKeeper()
    {
        var rooms = new LiveRoomRegistry(
            new KeeperLink(_bus, _bus.Keeper), Options.Create(new LiveHubOptions()), _time, NullLogger<LiveRoomRegistry>.Instance);
        return (rooms, new LiveKeeper(rooms, _bus, _time, NullLogger<LiveKeeper>.Instance));
    }

    /// <summary>The keeper dies without a word, and another one goes on with what was saved.</summary>
    private void ReplaceKeeper()
    {
        _keeper.Dispose();
        _bus.Keeper++;
        (_rooms, _keeper) = NewKeeper();
        _rooms.Restore(SavedRaces.FromBytes(_bus.Saved));
        _keeper.Sweep();
    }

    [Fact]
    public void A_race_is_seen_through_another_hub_than_the_one_that_its_collector_is_connected_to()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        var page = new Page(_b);
        anna.Announce().See();
        _bus.Deliver();

        page.OpenOnlyRoom();
        page.Follow("anna");
        page.Tower!.Drivers.Select(row => row.DriverKey).ShouldBe(["anna", "bo"]);

        anna.Laps = 1;
        anna.See().SendCar(LiveRate.Slow);
        _bus.Deliver();
        page.Read();
        page.Laps["anna"].Laps.ShouldHaveSingleItem();
        page.Slow["anna"].Payload.ToArray().ShouldBe("""{"n":1}"""u8.ToArray());
    }

    /// <summary>
    /// The driver sits in the garage and sends only timing. Whoever follows them then gets the last telemetry, also from a
    /// keeper that has taken over since, and has to see how old it is.
    /// </summary>
    [Fact]
    public void Telemetry_that_is_sent_again_says_when_it_came()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce().See();
        Wait(10);
        anna.See().SendCar(LiveRate.Slow);
        for (var i = 0; i < 60; i++)
        {
            Wait(1);
            anna.See();
        }

        _bus.Deliver();
        Follow().ShouldBe((10, 70));

        // The keeper does this every second.
        _rooms.Save();
        ReplaceKeeper();
        // That one goes before the hubs have said who is connected.
        ReplaceKeeper();
        Report();
        var known = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().RoomId;
        _rooms.FindByRoomId(known)!.LatestSlowFrameFor("anna")!.SessionSeconds.ShouldBe(10, 0.001);
        Follow().ShouldBe((10, 70));

        void Wait(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

        (double Telemetry, double Timing) Follow()
        {
            var page = new Page(_b);
            _bus.Deliver();
            page.OpenOnlyRoom();
            page.Follow("anna");
            _bus.Deliver();
            page.Read();
            return (Math.Round(page.Slow["anna"].SessionSeconds, 3), Math.Round(page.Tower!.SessionSeconds, 3));
        }
    }

    /// <summary>
    /// The collector is connected but sends no timing, like a game that is paused. Whoever opens the session, or was there
    /// when a message got lost or another keeper took over, gets the same timing again, and has to see how old it is.
    /// </summary>
    [Fact]
    public void Timing_that_is_sent_again_says_how_old_it_is()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce().See();
        _bus.Deliver();
        var watching = new Page(_b);
        watching.OpenOnlyRoom();
        watching.Tower!.AgeSeconds.ShouldBe(0);

        Wait(2);
        AgeForWhoComes().ShouldBe(2);
        Wait(2);
        AgeForWhoComes().ShouldBe(4);

        Wait(1);
        _bus.Fates = () => TestLiveBus.Fate.GetsLost;
        _keeper.Sweep();
        _bus.Fates = null;
        _keeper.Sweep();
        _bus.Deliver();
        Report();
        AgeForWhoWatches().ShouldBe(5);

        Wait(1);
        _rooms.Save();
        ReplaceKeeper();
        // The first tells the keeper who is connected, and with the second the hubs ask for everything.
        Report();
        Report();
        AgeForWhoWatches().ShouldBe(6);
        AgeForWhoComes().ShouldBe(6);

        anna.See();
        AgeForWhoWatches().ShouldBe(0);
        AgeForWhoComes().ShouldBe(0);

        void Wait(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

        double AgeForWhoComes()
        {
            _bus.Deliver();
            var page = new Page(_b);
            page.OpenOnlyRoom();
            return Math.Round(page.Tower!.AgeSeconds, 3);
        }

        double AgeForWhoWatches()
        {
            _bus.Deliver();
            watching.Read();
            return Math.Round(watching.Tower!.AgeSeconds, 3);
        }
    }

    /// <summary>A replay that is paused sends the same timing again every second. The page would otherwise say that nothing comes.</summary>
    [Fact]
    public void Timing_of_a_paused_replay_is_never_old()
    {
        var anna = new Collector(_a, _time, "anna", "bo") { StandsStillSince = _time.GetUtcNow() };
        anna.Announce().See();
        _bus.Deliver();
        var watching = new Page(_b);
        watching.OpenOnlyRoom();
        for (var i = 0; i < 10; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            anna.See();
            Report();
            watching.Read();
            watching.Tower!.AgeSeconds.ShouldBe(0);
            watching.Tower.SessionSeconds.ShouldBe(0);

            _time.Advance(TimeSpan.FromSeconds(0.5));
            var page = new Page(_b);
            page.OpenOnlyRoom();
            page.Tower!.AgeSeconds.ShouldBe(0.5, 0.001);
        }
    }

    /// <summary>The timing itself got lost on its way to the keeper, but the hub also says every two seconds what came last.</summary>
    [Fact]
    public void Timing_of_a_paused_replay_that_got_lost_comes_with_the_next_report()
    {
        var anna = new Collector(_a, _time, "anna", "bo") { StandsStillSince = _time.GetUtcNow() };
        anna.Announce().See();
        _bus.Deliver();
        var watching = new Page(_b);
        watching.OpenOnlyRoom();
        _bus.Fates = () => TestLiveBus.Fate.GetsLost;
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            anna.See();
        }

        _bus.Fates = null;
        _time.Advance(TimeSpan.FromSeconds(0.2));
        Report();
        watching.Read();
        watching.Tower!.AgeSeconds.ShouldBe(0.2, 0.001);
        var page = new Page(_b);
        page.OpenOnlyRoom();
        page.Tower!.AgeSeconds.ShouldBe(0.2, 0.001);
    }

    /// <summary>
    /// Anna sees more cars but nothing comes from there any more, so the timing is Bo's after a while. What her hub says about
    /// the last timing takes long to arrive, and is not something new because of that.
    /// </summary>
    [Fact]
    public void A_report_that_was_long_on_its_way_makes_no_timing_new()
    {
        var anna = new Collector(_a, _time, "anna", "bo", "cy");
        var bo = new Collector(_b, _time, "bo", "anna");
        Drive([anna, bo], seconds: 3);
        var page = new Page(_b);
        page.OpenOnlyRoom();
        page.Tower!.Drivers.Count.ShouldBe(3);
        for (var i = 0; i < 18; i++)
        {
            if (i == 10)
            {
                _a.Reports.Report();
            }

            _time.Advance(TimeSpan.FromSeconds(0.2));
            if (i < 10)
            {
                _bus.Deliver();
            }
        }

        // What Bo sent meanwhile came by another way.
        bo.See();
        _bus.Deliver();
        page.Read();
        page.Tower!.Drivers.Count.ShouldBe(2);
        page.Tower.AgeSeconds.ShouldBe(0);

        bo.Disconnect();
        _bus.Deliver();
        page.Read();
        page.Tower!.Drivers.Count.ShouldBe(3);
        page.Tower.AgeSeconds.ShouldBe(3.6, 0.001);
    }

    /// <summary>The time of day of the PC is set, as Windows does by itself now and then.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(-60)]
    public void Setting_the_clock_makes_no_timing_old_or_new(int seconds)
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce().See();
        _bus.Deliver();
        _time.Advance(TimeSpan.FromSeconds(2));
        _time.SetBy = TimeSpan.FromSeconds(seconds);

        var roomId = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().RoomId;
        _rooms.FindByRoomId(roomId)!
            .Snapshot(_time.GetUtcNow())!.AgeSeconds.ShouldBe(2, 0.001);
        var page = new Page(_b);
        page.OpenOnlyRoom();
        page.Tower!.AgeSeconds.ShouldBe(2, 0.001);
    }

    [Fact]
    public void Two_collectors_of_one_race_come_together_through_two_hubs()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        var bo = new Collector(_b, _time, "bo", "anna");
        Drive([anna, bo], seconds: 3);

        var page = new Page(_a);
        page.List!.Rooms.ShouldHaveSingleItem().Publishers.Count.ShouldBe(2);
    }

    /// <summary>The page has answered before the next message comes, and doesn't ask a second time.</summary>
    [Fact]
    public void A_page_that_is_sent_on_finds_every_driver_there()
    {
        var bo = new Collector(_a, _time, "bo", "anna").Announce();
        _bus.Deliver();
        _time.Advance(TimeSpan.FromSeconds(0.1));
        var anna = new Collector(_a, _time, "anna", "bo", "cy").Announce();
        _bus.Deliver();
        var page = new Page(_b);
        page.Open(_rooms.BuildRooms(_time.GetUtcNow()).All.Single(room => room.Publishers[0].SimDriverId == "anna").RoomId);
        var before = page.RoomId;
        anna.See();
        _bus.Deliver();
        page.RoomId.ShouldBe(before);
        page.Follow("cy");

        _bus.Between = page.Read;
        Drive([bo, anna], seconds: 3, announce: false);

        page.RoomId.ShouldNotBe(before);
        page.ShouldShowWhatThereIs(_rooms, _time);
    }

    /// <summary>The connection breaks, and only the collector notices. It comes back through the other hub.</summary>
    [Fact]
    public void The_newest_connection_counts_whatever_the_old_hub_says_afterwards()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce().See();
        _bus.Deliver();
        var room = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem();

        _time.Advance(TimeSpan.FromSeconds(1));
        var again = anna.ConnectTo(_b);
        again.Announce().See();
        _bus.Deliver();
        _a.Reports.Report();
        anna.See().SendCar(LiveRate.Slow);
        _bus.Deliver();
        Publisher().ConnectedAtUtc.ShouldBe(again.Identity.ConnectedAtUtc);

        // Now that ends too, and the first hub has still not noticed.
        again.Disconnect();
        Report();
        _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().Publishers.ShouldBeEmpty();

        anna.Disconnect();
        var third = anna.ConnectTo(_a);
        third.Announce().See();
        Report();
        Publisher().ConnectedAtUtc.ShouldBe(third.Identity.ConnectedAtUtc);

        LivePublisherSummary Publisher()
        {
            var only = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem();
            only.RoomId.ShouldBe(room.RoomId);
            return only.Publishers.ShouldHaveSingleItem();
        }
    }

    /// <summary>It is from before the collector came, and would remove it.</summary>
    [Fact]
    public void A_list_that_comes_late_changes_nothing()
    {
        _bus.Fates = () => TestLiveBus.Fate.ComesAgainLate;
        _a.Reports.Report();
        _bus.Deliver();
        _bus.Fates = null;

        new Collector(_a, _time, "anna", "bo").Announce().See();
        _bus.Deliver();
        _bus.DeliverLate();

        _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().Publishers.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_list_that_says_nothing_new_changes_nothing()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce().See().SendCar(LiveRate.Slow);
        Report();
        var (sent, before) = (_bus.SentToHubs, JsonSerializer.Serialize(_rooms.BuildRooms(_time.GetUtcNow())));

        _time.Advance(TimeSpan.FromSeconds(1));
        Report();

        _bus.SentToHubs.ShouldBe(sent);
        JsonSerializer.Serialize(_rooms.BuildRooms(_time.GetUtcNow())).ShouldBe(before);
    }

    /// <summary>The page was at another hub before, which had heard of it.</summary>
    [Fact]
    public void A_page_is_only_refused_when_the_keeper_does_not_know_the_room_either()
    {
        var one = new Page(_a);
        var none = new Page(_a);
        var isLate = false;
        _bus.Fates = () => isLate ? TestLiveBus.Fate.GetsLost : TestLiveBus.Fate.Arrives;
        new Collector(_b, _time, "anna", "bo").Announce().See();
        isLate = true;
        _bus.Deliver();
        var roomId = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().RoomId;

        one.Open(roomId);
        none.Open("there-is-none");
        one.State.ShouldBeNull();

        _bus.Fates = null;
        Report();
        Report();
        one.Read();
        one.ShouldShowWhatThereIs(_rooms, _time);
        Should.Throw<ShouldAssertException>(none.Read).Message.ShouldContain(LiveErrorCodes.RoomClosed);
    }

    /// <summary>The list was on its way already when the page asked, and says nothing about what is newer.</summary>
    [Fact]
    public void A_page_is_not_refused_by_what_is_older_than_its_question()
    {
        _keeper.Sweep();
        new Collector(_b, _time, "anna", "bo").Announce().See();
        _bus.DeliverToKeeper();

        var page = new Page(_a);
        page.Open(_rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().RoomId);
        page.Follow("bo");
        _bus.Between = page.Read;
        Report();

        page.ShouldShowWhatThereIs(_rooms, _time);
        page.Laps.ShouldContainKey("bo");
    }

    /// <summary>The page was at another hub before, which had heard of the driver.</summary>
    [Fact]
    public void A_driver_whom_the_hub_has_not_heard_of_is_not_refused()
    {
        var anna = new Collector(_b, _time, "anna", "bo").Announce();
        _bus.Deliver();
        var page = new Page(_a);
        page.OpenOnlyRoom();

        anna.See();
        page.Follow("bo");
        page.Read();
        page.Laps.ShouldBeEmpty();

        Report();
        page.Read();
        page.Laps.ShouldContainKey("bo");
    }

    /// <summary>Otherwise a race that is paused would look as if it went on, and a driver who comes back would be lost.</summary>
    [Fact]
    public void Asking_for_a_driver_changes_nothing_else()
    {
        var anna = new Collector(_b, _time, "anna", "bo").Announce();
        new Collector(_b, _time, "eva", "bo").Announce().See();
        _bus.Deliver();
        var page = new Page(_a);
        page.Open(_rooms.BuildRooms(_time.GetUtcNow()).All.Single(room => room.Publishers[0].SimDriverId == "anna").RoomId);
        page.Follow("anna");
        anna.Disconnect();
        _bus.Deliver();
        page.Read();
        var state = page.State;

        // What nobody has heard of, again and again, and the hub has asked already.
        page.Ask("nobody");
        _a.Reports.Report();
        page.Ask("nobody");
        page.Ask("nobody-else");
        _bus.Deliver();
        Should.Throw<ShouldAssertException>(page.Read).Message.ShouldContain(LiveErrorCodes.UnknownDriver);

        anna.ConnectTo(_a).Announce().SendCar(LiveRate.Slow);
        _bus.Deliver();
        page.Read();
        page.State.ShouldBeSameAs(state);
        page.Slow.ShouldContainKey("anna");
    }

    /// <summary>The hub had asked for the first time, before the driver came.</summary>
    [Fact]
    public void Who_asks_again_is_not_refused_by_the_answer_from_before()
    {
        var eva = new Collector(_b, _time, "eva", "finn").Announce();
        _bus.Deliver();
        var page = new Page(_a);
        page.OpenOnlyRoom();
        page.Ask("finn");
        _a.Reports.Report();
        _bus.DeliverToKeeper();

        page.Forget("finn");
        page.Read();
        page.Follow("finn");
        _bus.Between = page.Read;
        eva.See();

        Report();
        page.Read();
        page.ShouldShowWhatThereIs(_rooms, _time);
    }

    /// <summary>Its clock may be behind that of the other hub.</summary>
    [Fact]
    public void A_connection_has_a_higher_number_than_any_that_the_hub_has_heard_of()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce();
        _bus.Deliver();
        var connection = anna.Identity.Connection;

        var behind = new Hub(_bus, new FakeTimeProvider(_time.GetUtcNow().AddMinutes(-5)));
        behind.Reports.Report();
        _bus.Deliver();
        anna.ConnectTo(behind).Announce().Identity.Connection.ShouldBeGreaterThan(connection);
        _bus.Deliver();

        _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().Publishers.ShouldHaveSingleItem()
            .ConnectedAtUtc.ShouldBe(_time.GetUtcNow().AddMinutes(-5));
    }

    /// <summary>Also a long time after the new one began, and when that has ended.</summary>
    [Fact]
    public void An_old_connection_does_not_come_back_after_the_new_one_has_ended()
    {
        var old = new Collector(_a, _time, "anna", "bo").Announce();
        _time.Advance(TimeSpan.FromSeconds(1));
        var newest = old.ConnectTo(_b).Announce();
        Report();
        for (var i = 0; i < 20; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            Report();
            _keeper.Sweep();
        }

        newest.Disconnect();
        Report();
        _keeper.Sweep();
        old.See();
        Report();

        _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().Publishers.ShouldBeEmpty();
    }

    /// <summary>One room more than it knows of is not the end of a session.</summary>
    [Fact]
    public void A_page_waits_while_its_hub_does_not_know_the_races_yet()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce().See();
        _bus.Deliver();
        var roomId = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().RoomId;

        var starting = new Hub(_bus, _time);
        var page = new Page(starting);
        page.List.ShouldBeNull();
        page.Open(roomId);
        page.Follow("anna");
        page.Tower.ShouldBeNull();
        anna.See();
        _bus.Deliver();
        page.Read();

        starting.Reports.Report();
        _bus.Deliver();
        page.Read();
        page.ShouldShowWhatThereIs(_rooms, _time);
    }

    [Fact]
    public void Collectors_of_a_hub_that_is_gone_are_gone()
    {
        new Collector(_a, _time, "anna", "bo").Announce().See();
        new Collector(_b, _time, "cy").Announce().See();
        _bus.Deliver();

        for (var i = 0; i < 4; i++)
        {
            _time.Advance(HubReports.Interval);
            _b.Reports.Report();
            _bus.Deliver();
        }

        _keeper.Sweep();
        _rooms.BuildRooms(_time.GetUtcNow()).All.SelectMany(room => room.Publishers).ShouldHaveSingleItem().SimDriverId.ShouldBe("cy");
    }

    /// <summary>A race that is paused would look as if it went on.</summary>
    [Fact]
    public void What_another_hub_missed_is_not_repeated_to_those_who_have_it()
    {
        new Collector(_a, _time, "anna", "bo").Announce().See();
        _bus.Deliver();
        var page = new Page(_a);
        page.OpenOnlyRoom();
        var tower = page.Tower;

        new Hub(_bus, _time).Reports.Report();
        _bus.Deliver();
        page.Read();

        page.Tower.ShouldBeSameAs(tower);
        _a.Copies.NextQuestion().ShouldBeNull();
    }

    /// <summary>JSON has no way to write it, so it would end the live view of everybody.</summary>
    [Fact]
    public void A_number_that_is_none_is_not_known()
    {
        var anna = new Collector(_a, _time, "anna", "bo") { Remaining = double.NaN };
        anna.Announce().See();
        _bus.Deliver();

        var page = new Page(_b);
        page.OpenOnlyRoom();
        page.Tower!.Drivers.ShouldAllBe(row => row.TrackPositionFraction == null);
    }

    /// <summary>
    /// It dies just after two races became one. The page is on its way from one to the other, and has laps from before.
    /// </summary>
    [Fact]
    public void Another_keeper_goes_on_with_the_same_race()
    {
        var bo = new Collector(_a, _time, "bo", "anna").Announce();
        _bus.Deliver();
        _time.Advance(TimeSpan.FromSeconds(0.1));
        var anna = new Collector(_b, _time, "anna", "bo") { Laps = 1 }.Announce();
        _bus.Deliver();
        var page = new Page(_a);
        page.Open(_rooms.BuildRooms(_time.GetUtcNow()).All.Single(room => room.Publishers[0].SimDriverId == "anna").RoomId);
        bo.Laps = 1;
        Drive([bo, anna], seconds: 1, announce: false);
        anna.Laps = bo.Laps = 2;
        Drive([bo, anna], seconds: 2, announce: false);
        var only = _rooms.BuildRooms(_time.GetUtcNow()).All.ShouldHaveSingleItem().RoomId;

        _rooms.Save();
        ReplaceKeeper();
        bo.Disconnect();
        anna.Disconnect();
        Report();
        page.Read();
        page.Follow("bo");
        page.RoomId.ShouldBe(only);

        // All collectors have lost their connection, and come back later than after a short hiccup.
        for (var i = 0; i < 12; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(5));
            _keeper.Sweep();
            Report();
        }

        (bo, anna) = (bo.ConnectTo(_b), anna.ConnectTo(_a));
        bo.Laps = anna.Laps = 3;
        Drive([bo, anna], seconds: 1);
        page.Read();
        page.RoomId.ShouldBe(only);
        page.Laps["bo"].Laps.Select(lap => lap.LapTimeMs).ShouldBe([82_000, 83_000]);
        page.ShouldShowWhatThereIs(_rooms, _time);
    }

    /// <summary>It dies before it has saved the races again by itself.</summary>
    [Fact]
    public void The_next_keeper_knows_where_a_room_has_gone()
    {
        var bo = new Collector(_a, _time, "bo", "anna").Announce();
        var anna = new Collector(_b, _time, "anna", "bo").Announce();
        _bus.Deliver();
        var before = _rooms.BuildRooms(_time.GetUtcNow()).All.Select(room => room.RoomId).ToArray();
        before.Length.ShouldBe(2);
        Drive([bo, anna], seconds: 2, announce: false);

        ReplaceKeeper();

        var known = _rooms.BuildRooms(_time.GetUtcNow());
        var only = known.All.ShouldHaveSingleItem().RoomId;
        known.MovedTo.ShouldBe(new Dictionary<string, string> { [before.Single(room => room != only)] = only });
    }

    /// <summary>The first that the next keeper hears can be from the collector that is behind, and from a while ago.</summary>
    [Fact]
    public void The_next_keeper_does_not_take_what_is_older_for_news()
    {
        var bo = new Collector(_a, _time, "bo", "anna") { Yellow = false }.Announce();
        var anna = new Collector(_b, _time, "anna", "bo") { Yellow = false }.Announce();
        Drive([bo, anna], seconds: 2, announce: false);
        var page = new Page(_a);
        page.OpenOnlyRoom();
        page.Follow("anna");
        anna.Laps = 1;
        anna.Yellow = true;
        Drive([anna], seconds: 4, announce: false);
        page.Read();
        page.Tower!.Sectors.ShouldHaveSingleItem().Yellow.ShouldBe(true);

        _rooms.Save();
        ReplaceKeeper();
        anna.Disconnect();
        Report();

        // Now the hub has heard of the new keeper, and asks it for everything.
        Report();
        page.Read();
        page.Tower!.Drivers.ShouldAllBe(row => row.CompletedLaps == 0);
        page.Tower.Sectors.ShouldBeNull();

        _time.Advance(TimeSpan.FromSeconds(0.5));
        bo.See();
        _bus.Deliver();
        page.Read();
        page.Laps["anna"].Laps.ShouldHaveSingleItem();
    }

    /// <summary>It was frozen, and doesn't know yet that there is another one.</summary>
    [Fact]
    public void A_keeper_that_wakes_up_changes_nothing()
    {
        var anna = new Collector(_a, _time, "anna", "bo").Announce().See();
        _bus.Deliver();
        var page = new Page(_a);
        page.OpenOnlyRoom();
        _rooms.Save();
        var frozen = _rooms;
        ReplaceKeeper();
        Report();
        var saved = _bus.Saved;

        frozen.RemovePublisher(anna.Identity);
        frozen.Save();
        frozen.SendEverything();
        _bus.Deliver();

        _bus.Saved.ShouldBeSameAs(saved);
        page.Read();
        page.ShouldShowWhatThereIs(_rooms, _time);
        page.Tower.ShouldNotBeNull();
    }

    [Fact]
    public void A_message_that_cannot_be_read_does_no_harm()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce();
        _bus.SendToKeeper(new byte[] { 1, 2, 3 });
        _bus.SendToHubs(_bus.Keeper, "{"u8.ToArray());
        anna.See();
        _bus.Deliver();
        _a.Copies.NextQuestion()!.Everything.ShouldBeTrue();
        Report();

        var page = new Page(_b);
        page.OpenOnlyRoom();
        page.ShouldShowWhatThereIs(_rooms, _time);
    }

    /// <summary>
    /// Two races that begin as five rooms, with drivers who come, go and change hubs, on a bus that loses and repeats. It
    /// doesn't matter what happens on the way. In the end every page shows exactly what the keeper has.
    /// </summary>
    [Fact]
    public void Whatever_gets_lost_the_pages_show_the_same_as_the_keeper_a_moment_later()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var test = new SeveralHubsTests();
            test.DriveWithAccidents(new Random(seed), keepersDie: seed % 2 == 1, $"seed {seed}");
        }
    }

    private void DriveWithAccidents(Random random, bool keepersDie, string because)
    {
        string[] first = ["anna", "bo", "cy"], second = ["di", "ed"];
        var collectors = first.Select(driver => (Driver: driver, Others: first)).Concat(second.Select(driver => (Driver: driver, Others: second)))
            .Select(one => new Collector(random.Next(2) == 0 ? _a : _b, _time, one.Driver, [.. one.Others.Except([one.Driver])])).ToList();
        Page[] pages = [new Page(_a), new Page(_a), new Page(_b), new Page(_b)];
        _bus.Fates = () => random.Next(100) switch
        {
            < 10 => TestLiveBus.Fate.GetsLost,
            < 15 => TestLiveBus.Fate.ComesTwice,
            < 20 => TestLiveBus.Fate.ComesAgainLate,
            _ => TestLiveBus.Fate.Arrives,
        };

        // Some pages are quick, and have answered one message before the next one comes.
        if (random.Next(2) == 0)
        {
            _bus.Between = () => Array.ForEach(pages, page => page.Read());
        }

        foreach (var collector in collectors)
        {
            collector.Announce();
        }

        for (var step = 0; step < 40; step++)
        {
            _time.Advance(TimeSpan.FromSeconds(0.5));
            for (var i = 0; i < collectors.Count; i++)
            {
                if (random.Next(25) == 0)
                {
                    if (random.Next(3) > 0)
                    {
                        collectors[i].Disconnect();
                    }

                    collectors[i] = collectors[i].ConnectTo(random.Next(2) == 0 ? _a : _b).Announce();
                }

                collectors[i].Laps = step / 6;
                collectors[i].See().SendCar(step % 2 == 0 ? LiveRate.Slow : LiveRate.Fast);
            }

            if (step % 4 == 0)
            {
                _a.Reports.Report();
                _b.Reports.Report();
            }

            _bus.Deliver();
            if (step % 2 == 0)
            {
                _rooms.Save();
            }

            if (keepersDie && random.Next(10) == 0)
            {
                ReplaceKeeper();
            }

            if (step % 7 == 0)
            {
                _bus.DeliverLate();
                _keeper.Sweep();
            }

            foreach (var page in pages)
            {
                page.Read();
                if (page.RoomId is null && page.List is { Rooms: { Count: > 0 } open })
                {
                    page.Open(open[random.Next(open.Count)].RoomId);
                }

                // Somebody clicks on a row.
                foreach (var row in page.Tower?.Drivers.Where(row => row.DriverKey is "anna" or "di") ?? [])
                {
                    page.Follow(row.DriverKey);
                }
            }
        }

        // Nobody drives any more, so only what repairs itself can still change anything.
        _bus.Fates = null;
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(HubReports.Interval);
            Report();
            _keeper.Sweep();
            _bus.Deliver();
            foreach (var page in pages)
            {
                page.Read();
            }
        }

        var rooms = _rooms.BuildRooms(_time.GetUtcNow()).All;
        rooms.Count.ShouldBe(2, because);
        rooms.SelectMany(room => room.Publishers).Select(publisher => publisher.SimDriverId)
            .ShouldBe(["anna", "bo", "cy", "di", "ed"], ignoreOrder: true, because);
        foreach (var page in pages)
        {
            page.ShouldShowWhatThereIs(_rooms, _time, because);

            // And what the keeper has is what was driven. Counted from the first lap that anybody saw the end of.
            foreach (var laps in page.Laps.Values.Select(laps => laps.Laps).Where(laps => laps.Count > 0))
            {
                laps.Select(lap => lap.LapNumber).ShouldBe(Enumerable.Range(laps[0].LapNumber, collectors[0].Laps - laps[0].LapNumber + 1), because);
                laps.Where(lap => lap.LapTimeMs is not null).ShouldAllBe(lap => lap.LapTimeMs == (80 + lap.LapNumber) * 1000);
                laps[^1].LapTimeMs.ShouldNotBeNull(because);
            }

            page.Laps.Values.ShouldContain(laps => laps.Laps.Count > 2, because);
        }
    }

    private void Drive(Collector[] collectors, int seconds, bool announce = true)
    {
        foreach (var collector in announce ? collectors : [])
        {
            collector.Announce();
        }

        for (var i = 0; i < seconds * 2; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(0.5));
            foreach (var collector in collectors)
            {
                collector.See();
            }

            _bus.Deliver();
        }
    }

    private void Report()
    {
        _a.Reports.Report();
        _b.Reports.Report();
        _bus.Deliver();
    }

    /// <summary>A PC whose time of day can be set. How much time has passed stays right.</summary>
    private sealed class SettableTime(DateTimeOffset start) : FakeTimeProvider(start)
    {
        public TimeSpan SetBy { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + SetBy;

        /// <summary>The base reads it off the time of day.</summary>
        public override long GetTimestamp() => base.GetTimestamp() - SetBy.Ticks;
    }

    /// <summary>The half of a hub that has the connections.</summary>
    private sealed class Hub
    {
        public Hub(ILiveBus bus, TimeProvider time)
        {
            var link = new HubLink(bus);
            var connections = new ConnectionNumbers(time);
            Time = time;
            Collectors = new LiveCollectors(link, connections, time);
            Copies = new LiveRoomCopies(new LiveViewerRegistry(), connections, link, bus, time, NullLogger<LiveRoomCopies>.Instance);
            Reports = new HubReports(Collectors, Copies, link, time);
        }

        public TimeProvider Time { get; }

        public LiveCollectors Collectors { get; }

        public LiveRoomCopies Copies { get; }

        public HubReports Reports { get; }
    }

    private sealed class Collector(Hub hub, FakeTimeProvider time, string driver, params string[] others)
    {
        private Guid _clientId = Guid.NewGuid();
        private Guid _recordingId = Guid.NewGuid();
        private int _cars;

        public LivePublisherIdentity Identity { get; private set; } = null!;

        public int Laps { get; set; }

        /// <summary>Whether it sees a yellow flag, or null when it says nothing about that.</summary>
        public bool? Yellow { get; set; }

        /// <summary>What is left of the race, instead of what is right. No place is right then either.</summary>
        public double? Remaining { get; init; }

        /// <summary>When the game stopped, if it did. It sends the same again then.</summary>
        public DateTimeOffset? StandsStillSince { get; init; }

        public Collector Announce()
        {
            Identity = hub.Collectors.Connect(_clientId, driver, "1", replayId: null);
            hub.Collectors.Say(Identity, LiveDtoFactory.SessionFrame(_recordingId, simDriverId: driver));
            return this;
        }

        public Collector ConnectTo(Hub other) => new(other, time, driver, others)
        {
            _clientId = _clientId, _recordingId = _recordingId, _cars = _cars, Laps = Laps,
        };

        public Collector See()
        {
            var now = StandsStillSince ?? time.GetUtcNow();
            var seconds = (now - DateTimeOffset.Parse("2026-08-16T12:00:00Z", null)).TotalSeconds;
            hub.Collectors.Say(Identity, new LiveStandingsFrame(
                _recordingId,
                now,
                seconds,
                [
                    .. others.Append(driver).Order().Select((id, place) => LiveDtoFactory.Driver(
                        id, id, place + 1, Laps, Laps > 0 ? TimeSpan.FromSeconds(80 + Laps) : null) with
                    { TrackPositionFraction = (float)((Remaining ?? seconds / 80 + place * 0.1) % 1) }),
                ],
                SecondsRemaining: Remaining ?? 3600 - seconds)
            {
                Sectors = Yellow is { } yellow ? [new LiveTrackSectorDto(0, yellow)] : [],
            });
            return this;
        }

        public Collector SendCar(LiveRate rate)
        {
            hub.Collectors.Say(Identity, new LiveCarFrame(
                _recordingId, time.GetUtcNow(), rate, System.Text.Encoding.UTF8.GetBytes($$"""{"n":{{++_cars}}}""")));
            return this;
        }

        public void Disconnect() => hub.Collectors.Disconnect(Identity);
    }

    /// <summary>What a browser does with what it gets.</summary>
    private sealed class Page
    {
        private readonly Hub _hub;
        private readonly LiveViewer _viewer = new();
        private readonly HashSet<string> _followed = [];

        public Page(Hub hub)
        {
            _hub = hub;
            hub.Copies.Add(_viewer);
            Read();
        }

        public RoomListMessage? List { get; private set; }

        public string? RoomId { get; private set; }

        public SessionStateMessage? State { get; private set; }

        public TowerSnapshotMessage? Tower { get; private set; }

        private DateTimeOffset _towerCameAt;

        public Dictionary<string, LapHistoryMessage> Laps { get; } = [];

        public Dictionary<string, CarFrameMessage> Slow { get; } = [];

        public void OpenOnlyRoom()
        {
            Read();
            Open(List!.Rooms.ShouldHaveSingleItem().RoomId);
        }

        public void Open(string roomId)
        {
            (RoomId, State, Tower) = (roomId, null, null);
            Laps.Clear();
            Slow.Clear();
            _hub.Copies.Watch(_viewer, roomId);
            foreach (var driver in _followed)
            {
                Ask(driver);
            }

            Read();
        }

        public void Follow(string driver)
        {
            if (_followed.Add(driver))
            {
                Ask(driver);
                Read();
            }
        }

        public void Ask(string driver)
        {
            _hub.Copies.Focus(_viewer, driver);
            _hub.Copies.SubscribeLapHistory(_viewer, driver);
        }

        public void Forget(string driver)
        {
            _viewer.Unfocus(driver);
            _viewer.UnsubscribeLapHistory(driver);
        }

        public void Read()
        {
            while (_viewer.Queue.TryRead() is { } message)
            {
                switch (message)
                {
                    case RoomListMessage list:
                        List = list;
                        break;
                    case SessionStateMessage state:
                        state.RoomId.ShouldBe(RoomId);
                        State = state;
                        break;
                    case TowerSnapshotMessage tower:
                        tower.RoomId.ShouldBe(RoomId);
                        (Tower, _towerCameAt) = (tower, _hub.Time.GetUtcNow());
                        break;
                    case LapHistoryMessage laps:
                        laps.RoomId.ShouldBe(RoomId);
                        Laps[laps.DriverKey] = laps;
                        break;
                    case CarFrameMessage car:
                        car.RoomId.ShouldBe(RoomId);
                        if (car.Rate is LiveRate.Slow)
                        {
                            Slow[car.DriverKey] = car;
                        }

                        break;
                    case RoomMovedMessage moved:
                        moved.RoomId.ShouldBe(RoomId);
                        Open(moved.MovedTo);
                        break;
                    case LiveErrorMessage { Code: not LiveErrorCodes.NoTelemetryForDriver } error:
                        // A page doesn't ask a second time.
                        throw new ShouldAssertException($"The page was refused: {error.Code}.");
                }
            }
        }

        public void ShouldShowWhatThereIs(LiveRoomRegistry rooms, TimeProvider time, string? because = null)
        {
            var now = time.GetUtcNow();
            List!.Rooms.Select(room => (room.RoomId, room.DriverCount, room.Publishers.Count))
                .ShouldBe(rooms.BuildRooms(now).All.Select(room => (room.RoomId, room.DriverCount, room.Publishers.Count)), ignoreOrder: true, because);

            var there = rooms.FindByRoomId(RoomId.ShouldNotBeNull(because)).ShouldNotBeNull(because).Contents(now);
            State.ShouldBe(there.SessionState, because);
            Json(Tower! with { CapturedAtUtc = default, AgeSeconds = 0 })
                .ShouldBe(Json(there.Tower! with { CapturedAtUtc = default, AgeSeconds = 0 }), because);
            (Tower.AgeSeconds + (now - _towerCameAt).TotalSeconds).ShouldBe(there.Tower.AgeSeconds, 0.001, because);
            foreach (var driver in _followed.Where(driver => there.Tower.Drivers.Any(row => row.DriverKey == driver)))
            {
                Json(Laps[driver]).ShouldBe(Json(there.Laps.Single(laps => laps.DriverKey == driver)), because);
                if (there.Slow.SingleOrDefault(car => car.DriverKey == driver) is { } slow)
                {
                    Json(Slow[driver]).ShouldBe(Json(slow), because);
                }
            }
        }

        private static string Json<T>(T value) => JsonSerializer.Serialize(value, LiveViewJson.Default);
    }
}
