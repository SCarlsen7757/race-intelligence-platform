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
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-08-16T12:00:00Z", null));
    private readonly LiveRoomRegistry _rooms;
    private readonly LiveKeeper _keeper;
    private readonly Hub _a;
    private readonly Hub _b;

    public SeveralHubsTests()
    {
        _rooms = new LiveRoomRegistry(
            new KeeperLink(_bus, keeper: 1), Options.Create(new LiveHubOptions()), _time, NullLogger<LiveRoomRegistry>.Instance);
        _keeper = new LiveKeeper(_rooms, _bus, _time, NullLogger<LiveKeeper>.Instance);
        _a = new Hub(_bus, _time);
        _b = new Hub(_bus, _time);
        Report();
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

    [Fact]
    public void Two_collectors_of_one_race_come_together_through_two_hubs()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        var bo = new Collector(_b, _time, "bo", "anna");
        Drive([anna, bo], seconds: 3);

        var page = new Page(_a);
        page.List!.Rooms.ShouldHaveSingleItem().Publishers.Count.ShouldBe(2);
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

    [Fact]
    public void A_message_that_cannot_be_read_does_no_harm()
    {
        var anna = new Collector(_a, _time, "anna", "bo");
        anna.Announce();
        _bus.SendToKeeper(new byte[] { 1, 2, 3 });
        _bus.SendToHubs("{"u8.ToArray());
        anna.See();
        _bus.Deliver();
        _a.Copies.Hole.IsCompleted.ShouldBeTrue();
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
            test.DriveWithAccidents(new Random(seed), $"seed {seed}");
        }
    }

    private void DriveWithAccidents(Random random, string because)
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
        }
    }

    private void Drive(Collector[] collectors, int seconds)
    {
        foreach (var collector in collectors)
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

    /// <summary>The half of a hub that has the connections.</summary>
    private sealed class Hub
    {
        public Hub(ILiveBus bus, TimeProvider time)
        {
            var link = new HubLink(bus);
            Collectors = new LiveCollectors(link, time);
            Copies = new LiveRoomCopies(new LiveViewerRegistry(), bus, NullLogger<LiveRoomCopies>.Instance);
            Reports = new HubReports(Collectors, Copies, link, time);
        }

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
            var seconds = (time.GetUtcNow() - DateTimeOffset.Parse("2026-08-16T12:00:00Z", null)).TotalSeconds;
            hub.Collectors.Say(Identity, new LiveStandingsFrame(
                _recordingId,
                time.GetUtcNow(),
                seconds,
                [
                    .. others.Append(driver).Order().Select((id, place) => LiveDtoFactory.Driver(
                        id, id, place + 1, Laps, Laps > 0 ? TimeSpan.FromSeconds(80 + Laps) : null) with
                    { TrackPositionFraction = (float)((seconds / 80 + place * 0.1) % 1) }),
                ],
                SecondsRemaining: 3600 - seconds));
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
        private readonly HashSet<string> _refused = [];

        public Page(Hub hub)
        {
            _hub = hub;
            hub.Copies.Add(_viewer);
            Read();
        }

        private string _asked = "";

        public RoomListMessage? List { get; private set; }

        public string? RoomId { get; private set; }

        public SessionStateMessage? State { get; private set; }

        public TowerSnapshotMessage? Tower { get; private set; }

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
                Read();
            }

            Read();
        }

        public void Follow(string driver)
        {
            if (_followed.Add(driver) || _refused.Remove(driver))
            {
                Ask(driver);
                Read();
            }
        }

        private void Ask(string driver)
        {
            _asked = driver;
            _hub.Copies.Focus(_viewer, driver);
            _hub.Copies.SubscribeLapHistory(_viewer, driver);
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
                        Tower = tower;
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
                    case LiveErrorMessage { Code: LiveErrorCodes.UnknownDriver }:
                        _refused.Add(_asked);
                        break;
                    case LiveErrorMessage { Code: LiveErrorCodes.RoomClosed or LiveErrorCodes.UnknownRoom }:
                        throw new ShouldAssertException("The page was told that the session is gone.");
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
            Json(Tower! with { CapturedAtUtc = default }).ShouldBe(Json(there.Tower! with { CapturedAtUtc = default }), because);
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
