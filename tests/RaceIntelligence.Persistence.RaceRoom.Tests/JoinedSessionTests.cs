using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Several drivers record one race, and it is stored once.</summary>
[Collection(PostgresCollection.Name)]
public sealed class JoinedSessionTests(PostgresFixture fixture)
{
    private const double LapSeconds = 20;
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Drivers = ["Anna", "Bo", "Carl", "Computer"];

    /// <summary>What one driver's collector sees of the race. All of them are in it from the beginning to the end.</summary>
    /// <param name="Ahead">How far its clock is ahead, in seconds.</param>
    /// <param name="Phase">How long after a round moment it looks, in seconds.</param>
    private sealed record View(string Driver, Guid Id, double Ahead = 0, double Phase = 0, double From = 0, double To = 100, bool SeesStops = true)
    {
        /// <summary>The ids that the game gives this driver, by name. Usually none.</summary>
        public IReadOnlyDictionary<string, string> Ids { get; init; } = new Dictionary<string, string>();

        /// <summary>Those whom this driver sees with another name.</summary>
        public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();

        private DateTimeOffset At(double seconds) => Noon.AddSeconds(seconds + Ahead);

        /// <summary>The own car first, and the others in an order that is not the same for everybody.</summary>
        private string[] Order => [Driver, .. Drivers.Where(name => name != Driver).OrderBy(name => (name[0] * 7 + Driver[0]) % 5)];

        /// <summary>Everything, in parts of so many seconds.</summary>
        public List<TimingBatch> Batches(double seconds = 10)
        {
            List<TimingBatch> batches = [];
            for (var (from, number) = (From, 0); from < To; from += seconds)
            {
                var moments = Enumerable.Range(0, (int)(Math.Min(seconds, To - from) * 2)).Select(half => from + half * 0.5 + Phase).ToList();
                var cars = Order.Select((name, index) => (Name: name, Number: index)).ToList();
                batches.Add(new TimingBatch(
                    [.. cars.Select(car => new SessionEntry
                    {
                        EntryNumber = car.Number,
                        DisplayName = Names.GetValueOrDefault(car.Name, car.Name),
                        SimDriverId = Ids.GetValueOrDefault(car.Name),
                        SimCarId = "car",
                        CarNumber = 1,
                        FirstSeenAtUtc = At(From + Phase),
                        LastSeenAtUtc = At(moments[^1]),
                        GridPosition = From > 0 ? null : 1 + Array.IndexOf(Drivers, car.Name),
                        CompletedLaps = LapsAt(car.Name, moments[^1]),
                    })],
                    [.. moments.Select(moment => new TimingSnapshot
                    {
                        SnapshotNumber = number++,
                        CapturedAtUtc = At(moment),
                        // Tells whose it is, and which car.
                        SecondsRemaining = moment,
                        SimulationTime = moment - From,
                        Cars = [.. cars.Select(car => new TimingCar
                        {
                            EntryNumber = car.Number, Position = 1 + Array.IndexOf(Drivers, car.Name), CompletedLaps = LapsAt(car.Name, moment),
                        })],
                    })],
                    [.. cars.SelectMany(car => Enumerable.Range(1, 4)
                        .Where(lap => Crossing(car.Name, lap) > moments[0] - 0.5 && Crossing(car.Name, lap) <= moments[^1])
                        .Select(lap => new TimedLap
                        {
                            EntryNumber = car.Number,
                            LapNumber = lap,
                            CrossedAtUtc = At(Crossing(car.Name, lap)),
                            LapTimeMs = (float)LapSeconds * 1000,
                            // Each of them is told about another sector.
                            SectorTimesMs = Driver == "Bo" ? [1000, null, null] : Driver == "Carl" ? [null, 2000, null] : [],
                            GameSeconds = Crossing(car.Name, lap) - From,
                        }))],
                    [.. cars.Where(car => car.Name == "Carl" && from <= 45 && 45 < from + seconds)
                        .Select(car => new PitVisit { EntryNumber = car.Number, EnteredAtUtc = At(45 + Phase), InLap = 3, OutLap = 3, Seconds = 5 + Phase, Stopped = SeesStops })]));
            }

            return batches;
        }

        private static double Crossing(string name, int lap) => lap * LapSeconds + Array.IndexOf(Drivers, name) * 1.5;

        private static int LapsAt(string name, double moment) => Enumerable.Range(1, 4).Count(lap => Crossing(name, lap) <= moment);
    }

    /// <summary>Three who begin after each other. The clock of the first is not the one that is ahead.</summary>
    private static async Task<View[]> ThreeAsync(RaceRoomDbContext db, string track) =>
    [
        await StartAsync(db, track, new View("Anna", default, Ahead: 2, SeesStops: false)),
        await StartAsync(db, track, new View("Bo", default, Ahead: -3, Phase: 0.2)),
        await StartAsync(db, track, new View("Carl", default, Ahead: 6, Phase: 0.4, From: 30)),
    ];

    private static async Task<View> StartAsync(RaceRoomDbContext db, string track, View view)
    {
        // Two in the same millisecond have no order.
        await Task.Delay(2, TestContext.Current.CancellationToken);
        var started = view with { Id = Guid.CreateVersion7() };
        var created = await new RaceRoomRecordingWriter(db).CreateAsync(
            new SessionInfo
            {
                RecordingId = started.Id,
                GameVersion = SampleFactory.UniqueGameVersion(),
                Capabilities = SimCapabilities.None,
                TrackName = track,
                LayoutName = "Grand Prix",
                SessionType = SessionType.Race,
                SessionIteration = 1,
                StartedAtUtc = Noon.AddSeconds(view.From + view.Ahead),
                PlayerName = view.Names.GetValueOrDefault(view.Driver, view.Driver),
                SimDriverId = view.Ids.GetValueOrDefault(view.Driver)!,
            },
            schemaVersion: 1, new RecordingUploader(Guid.CreateVersion7(), DriverMismatch: false), TestContext.Current.CancellationToken);
        created.Value.ShouldBeOfType<RecordingCreated>();
        return started;
    }

    private async Task SendAsync(View view, params IEnumerable<TimingBatch> batches)
    {
        await using var db = fixture.CreateContext();
        foreach (var batch in batches)
        {
            await new TimingRepository(db).WriteAsync(view.Id, batch, TestContext.Current.CancellationToken);
            db.ChangeTracker.Clear();
        }
    }

    private async Task DriveAsync(View view, int lap)
    {
        await using var db = fixture.CreateContext();
        await new LapWriter(db).UpsertAsync(
            new LapInfo { RecordingId = view.Id, LapNumber = lap, LapTime = TimeSpan.FromSeconds(LapSeconds + lap), IsValid = true },
            TestContext.Current.CancellationToken);
    }

    /// <summary>Everything that is stored of a race, with names in place of numbers and ids.</summary>
    private static async Task<string> DescribeAsync(RaceRoomDbContext db, View[] views)
    {
        db.ChangeTracker.Clear();
        var ct = TestContext.Current.CancellationToken;
        var sessions = await db.Recordings.Where(recording => views.Select(view => view.Id).Contains(recording.Id))
            .Select(recording => recording.SessionId).Distinct().ToListAsync(ct);
        List<string> lines = [];
        string Name(Guid? id) => views.SingleOrDefault(view => view.Id == id)?.Driver ?? "nobody";
        string Clock(DateTimeOffset? at) => at is { } time ? Math.Round((time - Noon).TotalSeconds, 3).ToString(CultureInfo.InvariantCulture) : "-";
        foreach (var session in sessions.Order())
        {
            lines.Add($"session of {Name(session)}");
            var cars = await new TimingRepository(db).ListCarsAsync(session, ct);
            var names = cars.ToDictionary(car => car.Entry.EntryNumber, car => car.Entry.DisplayName);
            lines.AddRange(cars.OrderBy(car => car.Entry.DisplayName).SelectMany(car => (string[])
            [
                $"{car.Entry.DisplayName} grid {car.Entry.GridPosition} laps {car.Entry.CompletedLaps} from {Clock(car.Entry.FirstSeenAtUtc)} to {Clock(car.Entry.LastSeenAtUtc)} by {string.Join(',', car.RecordingIds.Select(id => Name(id)))}",
                .. car.Laps.Select(lap => $"  lap {lap.LapNumber} at {Clock(lap.CrossedAtUtc)} in {lap.LapTimeMs} {string.Join('/', lap.SectorTimesMs)} valid {lap.IsValid}"),
                .. car.PitVisits.Select(visit => $"  pits {visit.InLap} at {Clock(visit.EnteredAtUtc)} for {visit.Seconds} stopped {visit.Stopped}"),
            ]));
            lines.AddRange((await db.Laps.Where(lap => lap.SessionId == session).ToListAsync(ct))
                .Select(lap => $"{names[lap.EntryNumber]} {lap.LapNumber} timed by {Name(lap.TimedBy)} driven by {Name(lap.RecordingId)}").Order());
            lines.AddRange((await db.Recordings.Where(recording => recording.SessionId == session).OrderBy(recording => recording.Id).ToListAsync(ct))
                .Select(recording => $"{Name(recording.Id)} is {names[recording.EntryNumber]}, ahead {Math.Round(recording.ClockAhead.TotalSeconds, 3)}"));
            lines.AddRange((await new TimingRepository(db).ReadAsync(session, after: null, limit: 1_000, ct))
                .Select(snapshot => $"at {Clock(snapshot.CapturedAtUtc)} seen at {snapshot.SecondsRemaining}: "
                    + string.Join(", ", snapshot.Cars.OrderBy(car => car.Position).Select(car => $"{names[car.EntryNumber]} {car.CompletedLaps}"))));
        }

        return string.Join('\n', lines);
    }

    /// <summary>In every order that three can upload in: one after the other, and all at once.</summary>
    [Fact]
    public async Task Whoever_uploads_first_the_same_is_stored()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        List<string> stored = [];

        foreach (var order in orders)
        {
            var views = await ThreeAsync(db, SampleFactory.Unique("track"));
            foreach (var view in order.Select(index => views[index]))
            {
                await DriveAsync(view, 2);
                await SendAsync(view, view.Batches());
                await DriveAsync(view, 3);
            }

            stored.Add(await DescribeAsync(db, views));
        }

        var together = await ThreeAsync(db, SampleFactory.Unique("track"));
        await Task.WhenAll(together.Select(async view =>
        {
            foreach (var batch in view.Batches(seconds: 5))
            {
                await SendAsync(view, batch);
            }

            await DriveAsync(view, 2);
            await DriveAsync(view, 3);
        }));
        stored.Add(await DescribeAsync(db, together));

        stored.ShouldAllBe(one => one == stored[0]);
        var lines = stored[0].Split('\n');
        lines.Count(line => line.StartsWith("session", StringComparison.Ordinal)).ShouldBe(1);
        lines.ShouldContain("session of Anna");
        lines.ShouldContain("Bo is Bo, ahead -5");
        lines.ShouldContain("Carl is Carl, ahead 4");
        lines.ShouldContain("Computer 1 timed by Anna driven by nobody");
        lines.ShouldContain("Bo 2 timed by Anna driven by Bo");
        lines.ShouldContain("  lap 2 at 43.5 in 22000 1000/2000/ valid True", "the sectors are from Bo and Carl, and the clock is Anna's");
        lines.Where(line => line.StartsWith("  pits", StringComparison.Ordinal)).ShouldBe(["  pits 3 at 47.4 for 5.4 stopped True"], "Carl saw the most of it");
        // All of them are Anna's, who sees the whole race.
        lines.Where(line => line.StartsWith("at ", StringComparison.Ordinal)).ShouldAllBe(line => line.Contains(".5 seen") || !line.Contains(".5:"));
        lines.Count(line => line.StartsWith("at ", StringComparison.Ordinal)).ShouldBe(200);
    }

    /// <summary>With all the ids, or when each only knows their own. Both get every id that somebody knows.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drivers_with_an_id_are_joined_by_it_and_have_one_name(bool ofEverybody)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var ids = Drivers[..3].ToDictionary(name => name, name => SampleFactory.Unique(name));
        Dictionary<string, string> IdsOf(string driver) => ofEverybody ? ids : new() { [driver] = ids[driver] };
        // The names can only differ when the ids are there to say that it is the same driver.
        Dictionary<string, string> names = ofEverybody ? new() { ["Carl"] = "Carlos" } : [];
        List<string> stored = [];
        foreach (var annaFirst in new[] { true, false })
        {
            var track = SampleFactory.Unique("track");
            View[] views =
            [
                await StartAsync(db, track, new View("Anna", default) { Ids = IdsOf("Anna") }),
                await StartAsync(db, track, new View("Bo", default, Ahead: 4, Phase: 0.2) { Ids = IdsOf("Bo"), Names = names }),
            ];
            foreach (var view in annaFirst ? views : views.Reverse())
            {
                await SendAsync(view, view.Batches());
            }

            var cars = await new TimingRepository(db).ListCarsAsync(views[0].Id, ct);
            cars.Count.ShouldBe(4);
            cars.Count(car => car.RecordingIds.Count > 0).ShouldBe(2);
            var known = await db.Drivers.Where(driver => ids.Values.Contains(driver.SimDriverId)).ToDictionaryAsync(driver => driver.Id, driver => driver.SimDriverId, ct);
            var described = cars.Select(car => $"{car.Entry.DisplayName} {(car.Entry.DriverId is { } id ? known[id] : "nobody")} {car.Laps.Count}").Order().ToList();
            described.Count(car => car.Contains("nobody", StringComparison.Ordinal)).ShouldBe(ofEverybody ? 1 : 2);
            described.ShouldContain($"Anna {ids["Anna"]} 4");
            described.ShouldContain($"Bo {ids["Bo"]} 4");
            stored.Add(string.Join('\n', described));
        }

        stored[1].ShouldBe(stored[0]);
    }

    /// <summary>The order of the cars is not the same for everybody, so it must not say who is who.</summary>
    [Fact]
    public async Task Computer_drivers_with_one_name_are_told_apart_by_everybody_in_a_race()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.Unique("track");
        var ids = Drivers.ToDictionary(name => name, name => SampleFactory.Unique(name));
        string[] twins = [SampleFactory.Unique("ai:Twin"), SampleFactory.Unique("ai:Twin")];
        View[] views =
        [
            await StartAsync(db, track, new View("Anna", default) { Ids = ids }),
            await StartAsync(db, track, new View("Bo", default, Ahead: 4, Phase: 0.2) { Ids = ids }),
            await StartAsync(db, track, new View("Carl", default, Ahead: -2, Phase: 0.4) { Ids = ids }),
        ];

        foreach (var (view, index) in views.Select((view, index) => (view, index)))
        {
            await SendAsync(view, view.Batches().Select(batch => batch with
            {
                Entries =
                [
                    .. batch.Entries.Select(entry => entry with { IsComputer = entry.DisplayName == "Computer" }),
                    .. (index % 2 == 0 ? twins : twins.Reverse()).Select((id, number) => batch.Entries[0] with
                    {
                        EntryNumber = 10 + number, DisplayName = "Twin", SimDriverId = id, IsComputer = true, GridPosition = null, CompletedLaps = 0,
                    }),
                ],
            }));
        }

        var cars = await new TimingRepository(db).ListCarsAsync(views[0].Id, ct);
        cars.Select(car => (car.Entry.DisplayName, car.Entry.IsComputer, car.RecordingIds.Count)).Order()
            .ShouldBe([("Anna", false, 1), ("Bo", false, 1), ("Carl", false, 1), ("Computer", true, 0), ("Twin", true, 0), ("Twin", true, 0)]);
        cars.Select(car => car.Entry.DriverId).ShouldBeUnique();
        var meant = await db.RecordingEntries.Where(entry => entry.SessionId == views[0].Id)
            .Join(db.SessionEntries.Where(entry => EF.Property<Guid>(entry, TimingRepository.SessionId) == views[0].Id),
                recorded => recorded.EntryNumber, entry => entry.EntryNumber, (recorded, entry) => new { recorded.RecordingId, recorded.RecordedNumber, entry.DriverId })
            .Join(db.Drivers, entry => entry.DriverId, driver => driver.Id, (entry, driver) => new { entry.RecordingId, entry.RecordedNumber, driver.SimDriverId })
            .ToListAsync(ct);
        meant.Count.ShouldBe(18);
        foreach (var (view, index) in views.Select((view, index) => (view, index)))
        {
            meant.Where(entry => entry.RecordingId == view.Id && entry.RecordedNumber >= 10).OrderBy(entry => entry.RecordedNumber).Select(entry => entry.SimDriverId)
                .ShouldBe(index % 2 == 0 ? twins : twins.Reverse());
        }
    }

    /// <summary>The page shows the new name by then, but the race was driven with the old one, and Bo's game gives no id.</summary>
    [Fact]
    public async Task Somebody_can_change_their_name_before_another_uploads_the_race()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.Unique("track");
        Dictionary<string, string> annas = new() { ["Anna"] = SampleFactory.Unique("Anna") };
        var anna = await StartAsync(db, track, new View("Anna", default) { Ids = annas });
        var bo = await StartAsync(db, track, new View("Bo", default, Phase: 0.2) { Ids = new Dictionary<string, string> { ["Bo"] = SampleFactory.Unique("Bo") } });
        await SendAsync(anna, anna.Batches());
        // An hour later, on another track.
        await StartAsync(db, SampleFactory.Unique("track"), new View("Anna", default, From: 3600) { Ids = annas, Names = new Dictionary<string, string> { ["Anna"] = "Annika" } });

        await SendAsync(bo, bo.Batches());

        var cars = await new TimingRepository(db).ListCarsAsync(anna.Id, ct);
        cars.Select(car => car.Entry.DisplayName).Order().ShouldBe(["Annika", "Bo", "Carl", "Computer"]);
        cars.Count(car => car.RecordingIds.Count > 0).ShouldBe(2);
    }

    /// <summary>Two have one name and one kind of car, and only one of them an id. No lap says who is who.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_namesake_without_an_id_does_not_take_the_place_of_somebody_with_one(bool joinedBefore)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.Unique("track");
        var twin = SampleFactory.Unique("Twin");
        var anna = await StartAsync(db, track, new View("Anna", default));
        var bo = await StartAsync(db, track, new View("Bo", default, Phase: 0.2));
        // They come in the opposite order.
        TimingBatch With(TimingBatch batch, params string?[] ids) => batch with
        {
            Entries = [.. batch.Entries, .. ids.Select((id, index) => batch.Entries[0] with
            {
                EntryNumber = 10 + index, DisplayName = "Twin", SimDriverId = id, CompletedLaps = 0, GridPosition = null,
            })],
        };
        var (annas, bos) = (anna.Batches(), bo.Batches());
        if (joinedBefore)
        {
            await SendAsync(anna, annas[..^1]);
            await SendAsync(bo, bos[..^1]);
            await SendAsync(anna, With(annas[^1], twin, null));
            await SendAsync(bo, With(bos[^1], null, twin));
        }
        else
        {
            await SendAsync(anna, [With(annas[0], twin, null), .. annas[1..]]);
            await SendAsync(bo, [With(bos[0], null, twin), .. bos[1..]]);
        }

        var twins = (await new TimingRepository(db).ListCarsAsync(anna.Id, ct)).Where(car => car.Entry.DisplayName == "Twin").ToList();
        twins.Count.ShouldBe(2);
        twins.Count(car => car.Entry.DriverId is not null).ShouldBe(1);
        var known = twins.Single(car => car.Entry.DriverId is not null).Entry.EntryNumber;
        (await db.RecordingEntries.CountAsync(entry => entry.SessionId == anna.Id && entry.EntryNumber == known, ct)).ShouldBe(2);
    }

    [Fact]
    public async Task When_the_first_one_stops_the_timing_goes_on_with_another()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.Unique("track");
        var anna = await StartAsync(db, track, new View("Anna", default));
        var bo = await StartAsync(db, track, new View("Bo", default, Ahead: 4, Phase: 0.2));
        var late = anna.Batches();

        await SendAsync(anna, late[..6]);
        await SendAsync(bo, bo.Batches());
        await SendAsync(anna, late[7..]);

        var snapshots = await new TimingRepository(db).ReadAsync(anna.Id, after: null, limit: 1_000, ct);
        var apart = snapshots.Zip(snapshots.Skip(1), (one, next) => (next.CapturedAtUtc - one.CapturedAtUtc).TotalSeconds).ToList();
        apart.ShouldAllBe(seconds => seconds > 0 && seconds < 1.5, "nothing is missing, and no moment is there twice");
        snapshots.Where(snapshot => snapshot.CapturedAtUtc > Noon.AddSeconds(61) && snapshot.CapturedAtUtc < Noon.AddSeconds(69))
            .ShouldAllBe(snapshot => snapshot.CapturedAtUtc.Millisecond % 500 == 200);
        snapshots.ShouldAllBe(snapshot => snapshot.SimulationTime == null, "each game has its own");
        // In pages the same.
        var paged = new List<TimingSnapshot>();
        while (await new TimingRepository(db).ReadAsync(anna.Id, paged.LastOrDefault()?.CapturedAtUtc, limit: 7, ct) is { Count: > 0 } page)
        {
            paged.AddRange(page);
        }

        paged.Select(snapshot => snapshot.CapturedAtUtc).ShouldBe(snapshots.Select(snapshot => snapshot.CapturedAtUtc));
    }

    /// <summary>Anna has two laps in common with each of the others, which is not enough, and four with both of them together.</summary>
    [Fact]
    public async Task Two_that_become_one_can_be_what_a_third_was_waiting_for()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var views = await ThreeAsync(db, SampleFactory.Unique("track"));
        views = [views[0], views[1] with { Phase = 0 }, views[2] with { Phase = 0, From = 0 }];
        var parts = views.Select(view => view.Batches(seconds: 3)).ToList();

        await SendAsync(views[0], parts[0][13], parts[0][14]);
        await SendAsync(views[1], parts[1][14], parts[1][20], parts[1][21]);
        (await DescribeAsync(db, views[..2])).ShouldContain("session of Bo");
        await SendAsync(views[2], parts[2][13], parts[2][20], parts[2][21]);

        (await DescribeAsync(db, views)).Split('\n').Where(line => line.StartsWith("session", StringComparison.Ordinal)).ShouldBe(["session of Anna"]);
    }

    [Fact]
    public async Task Somebody_who_comes_back_is_the_same_driver_with_two_recordings()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.Unique("track");
        var anna = await StartAsync(db, track, new View("Anna", default, To: 45));
        var bo = await StartAsync(db, track, new View("Bo", default, Ahead: 1, Phase: 0.2));
        var again = await StartAsync(db, track, new View("Anna", default, From: 55));
        await DriveAsync(anna, 1);
        await DriveAsync(again, 3);
        // Counted again after coming back, and the first recording has the telemetry of it.
        await DriveAsync(again, 1);
        await SendAsync(anna, anna.Batches());
        await SendAsync(again, again.Batches());
        await SendAsync(bo, bo.Batches());

        var cars = await new TimingRepository(db).ListCarsAsync(anna.Id, ct);

        var one = cars.Single(car => car.RecordingIds.Contains(anna.Id));
        one.Entry.DisplayName.ShouldBe("Anna");
        one.Laps.Select(lap => lap.LapNumber).ShouldBe([1, 2, 3, 4]);
        var driven = await db.Laps.Where(lap => lap.SessionId == anna.Id && lap.RecordingId != null)
            .Select(lap => new { lap.LapNumber, lap.RecordingId }).ToListAsync(ct);
        driven.ShouldContain(lap => lap.LapNumber == 1 && lap.RecordingId == anna.Id);
        driven.ShouldContain(lap => lap.LapNumber == 3 && lap.RecordingId == again.Id);
    }

    [Fact]
    public async Task Every_id_still_finds_the_session_and_what_comes_later_goes_there()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var views = await ThreeAsync(db, SampleFactory.Unique("track"));
        foreach (var view in views.Reverse())
        {
            await SendAsync(view, view.Batches());
        }

        foreach (var view in views)
        {
            (await new SessionReadRepository(db).FindIdAsync(view.Id, ct)).ShouldBe(views[0].Id);
        }

        (await new SessionReadRepository(db).FindIdAsync(Guid.CreateVersion7(), ct)).ShouldBeNull();
        // The same again changes nothing.
        var before = await DescribeAsync(db, views);
        await SendAsync(views[1], views[1].Batches());
        (await DescribeAsync(db, views)).ShouldBe(before);

        await DriveAsync(views[2], 4);
        var lap = await db.Laps.SingleAsync(lap => lap.RecordingId == views[2].Id, ct);
        (lap.SessionId, lap.LapNumber).ShouldBe((views[0].Id, 4));
        (await db.SessionEntries.SingleAsync(entry => EF.Property<Guid>(entry, TimingRepository.SessionId) == views[0].Id && entry.EntryNumber == lap.EntryNumber, ct))
            .DisplayName.ShouldBe("Carl");
    }

    [Fact]
    public async Task The_same_people_on_another_track_are_not_joined()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        View[] views =
        [
            await StartAsync(db, SampleFactory.Unique("track"), new View("Anna", default)),
            await StartAsync(db, SampleFactory.Unique("track"), new View("Bo", default)),
        ];
        foreach (var view in views)
        {
            await SendAsync(view, view.Batches());
        }

        (await DescribeAsync(db, views)).Split('\n').Count(line => line.StartsWith("session", StringComparison.Ordinal)).ShouldBe(2);
    }
}
