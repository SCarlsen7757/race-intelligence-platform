using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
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
        /// <summary>What the game knows everybody by. Those on one track are the same people, unless a test says something else.</summary>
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
                        SimDriverId = Ids[car.Name],
                        SimCarId = "12405",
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
        var started = view with { Id = Guid.CreateVersion7(), Ids = view.Ids.Count > 0 ? view.Ids : Drivers.ToDictionary(name => name, name => $"{name} on {track}") };
        var created = await new RecordingWriter(db).CreateAsync(
            new SessionInfo
            {
                RecordingId = started.Id,
                GameVersion = SampleFactory.UniqueGameVersion(),
                TrackName = "Track " + track,
                SimTrackId = track,
                SimLayoutId = track,
                LayoutName = "Grand Prix",
                LayoutLengthMeters = view.Driver == "Anna" ? null : 5807,
                SessionType = SessionType.Race,
                SessionIteration = 1,
                StartedAtUtc = Noon.AddSeconds(view.From + view.Ahead),
                PlayerName = view.Names.GetValueOrDefault(view.Driver, view.Driver),
                SimDriverId = started.Ids[view.Driver],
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
        await using var db = fixture.CreateContext();
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        List<string> stored = [];

        foreach (var order in orders)
        {
            var views = await ThreeAsync(db, SampleFactory.UniqueId());
            foreach (var view in order.Select(index => views[index]))
            {
                await DriveAsync(view, 2);
                await SendAsync(view, view.Batches());
                await DriveAsync(view, 3);
            }

            stored.Add(await DescribeAsync(db, views));
        }

        var together = await ThreeAsync(db, SampleFactory.UniqueId());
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
        // All of them are Anna's, who sees the whole race. She looks at every half second, and the others in between.
        lines.Where(line => line.StartsWith("at ", StringComparison.Ordinal)).ShouldAllBe(line => Regex.IsMatch(line, @" seen at \d+(\.5)?:"));
        lines.Count(line => line.StartsWith("at ", StringComparison.Ordinal)).ShouldBe(200);
    }

    /// <summary>Bo knows Carl by another name.</summary>
    [Fact]
    public async Task Drivers_are_joined_by_their_id_and_have_one_name()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var ids = Drivers.ToDictionary(name => name, SampleFactory.Unique);
        Dictionary<string, string> names = new() { ["Carl"] = "Carlos" };
        List<string> stored = [];
        foreach (var annaFirst in new[] { true, false })
        {
            var track = SampleFactory.UniqueId();
            View[] views =
            [
                await StartAsync(db, track, new View("Anna", default) { Ids = ids }),
                await StartAsync(db, track, new View("Bo", default, Ahead: 4, Phase: 0.2) { Ids = ids, Names = names }),
            ];
            foreach (var view in annaFirst ? views : views.Reverse())
            {
                await SendAsync(view, view.Batches());
            }

            var cars = await new TimingRepository(db).ListCarsAsync(views[0].Id, ct);
            cars.Count(car => car.RecordingIds.Count > 0).ShouldBe(2);
            var known = await db.Drivers.Where(driver => ids.Values.Contains(driver.SimDriverId)).ToDictionaryAsync(driver => driver.Id, driver => driver.SimDriverId, ct);
            var described = cars.Select(car => $"{car.Entry.DisplayName} {known[car.Entry.DriverId]} {car.Laps.Count}").Order().ToList();
            described.Count.ShouldBe(4);
            described.ShouldContain($"Anna {ids["Anna"]} 4");
            described.ShouldContain($"Bo {ids["Bo"]} 4");
            stored.Add(string.Join('\n', described));
            (await new SessionReadRepository(db).FindAsync(views[0].Id, ct)).ShouldNotBeNull().LayoutLengthMeters.ShouldBe(5807, "only Bo's game said so");
        }

        stored[1].ShouldBe(stored[0]);
    }

    /// <summary>The order of the cars is not the same for everybody, so it must not say who is who.</summary>
    [Fact]
    public async Task Computer_drivers_with_one_name_are_told_apart_by_everybody_in_a_race()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
        var ids = Drivers.ToDictionary(name => name, SampleFactory.Unique);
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

    /// <summary>The recordings are one session already. Bo saw Eve begin again after one lap, and Anna only what came after.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Somebody_who_began_again_a_moment_ago_is_not_taken_for_who_they_were_before(bool annaFirst)
    {
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
        var anna = await StartAsync(db, track, new View("Anna", default));
        var bo = await StartAsync(db, track, new View("Bo", default, Phase: 0.2));
        await SendAsync(anna, anna.Batches()[..^1]);
        await SendAsync(bo, bo.Batches()[..^1]);
        TimingBatch With(View view, params SessionEntry[] eves)
        {
            var batch = view.Batches()[^1];
            return batch with
            {
                Entries = [.. batch.Entries, .. eves.Select(eve => eve with
                {
                    DisplayName = "Eve", SimDriverId = $"Eve on {track}", SimCarId = "12405", FirstSeenAtUtc = batch.Entries[0].LastSeenAtUtc, LastSeenAtUtc = batch.Entries[0].LastSeenAtUtc,
                })],
            };
        }

        var annas = With(anna, new SessionEntry { EntryNumber = 10, CompletedLaps = 0 });
        var bos = With(bo, new SessionEntry { EntryNumber = 11, CompletedLaps = 1, StartedAgain = true }, new SessionEntry { EntryNumber = 12, CompletedLaps = 0 });
        foreach (var (view, batch) in annaFirst ? [(anna, annas), (bo, bos)] : new[] { (bo, bos), (anna, annas) })
        {
            await SendAsync(view, batch);
        }

        var meant = await db.RecordingEntries.Where(entry => entry.SessionId == anna.Id && entry.RecordedNumber >= 10)
            .ToDictionaryAsync(entry => entry.RecordedNumber, entry => entry.EntryNumber, TestContext.Current.CancellationToken);
        meant[10].ShouldBe(meant[12]);
        meant[11].ShouldNotBe(meant[12]);
    }

    /// <summary>The page shows the new name by then, but the race was driven with the old one.</summary>
    [Fact]
    public async Task Somebody_can_change_their_name_before_another_uploads_the_race()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
        var ids = Drivers.ToDictionary(name => name, SampleFactory.Unique);
        var anna = await StartAsync(db, track, new View("Anna", default) { Ids = ids });
        var bo = await StartAsync(db, track, new View("Bo", default, Phase: 0.2) { Ids = ids });
        await SendAsync(anna, anna.Batches());
        // An hour later, on another track.
        await StartAsync(db, SampleFactory.UniqueId(), new View("Anna", default, From: 3600) { Ids = ids, Names = new Dictionary<string, string> { ["Anna"] = "Annika" } });

        await SendAsync(bo, bo.Batches());

        var cars = await new TimingRepository(db).ListCarsAsync(anna.Id, ct);
        cars.Select(car => car.Entry.DisplayName).Order().ShouldBe(["Annika", "Bo", "Carl", "Computer"]);
        cars.Count(car => car.RecordingIds.Count > 0).ShouldBe(2);
    }

    [Fact]
    public async Task When_the_first_one_stops_the_timing_goes_on_with_another()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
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

    /// <summary>Both look twice a second, and never at the same moment. Bo's go when Anna has them, whichever of the two is stored first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_moments_are_the_same_up_to_three_quarters_of_a_second(bool joinedBefore)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var views = await StoreApartAsync(db, SampleFactory.UniqueId());
        if (joinedBefore)
        {
            await new TimingRepository(db).JoinOthersAsync(views[1].Id, ct);
        }

        await SendAsync(views[1], Later(views[1], 109.249, 109.25, 110.75, 110.751, 120, 129.249, 130.75, 130.751));
        await SendAsync(views[0], Later(views[0], 110, 130));
        await new TimingRepository(db).JoinOthersAsync(views[1].Id, ct);

        var later = await new TimingRepository(db).ReadAsync(views[0].Id, after: Noon.AddSeconds(105), limit: 1_000, ct);
        later.Select(snapshot => snapshot.SecondsRemaining).ShouldBe([109.249, 110, 110.751, 120, 129.249, 130, 130.751]);
        later.ShouldAllBe(snapshot => snapshot.Cars.Count == Drivers.Length);
        // Those of the moments that are gone went with them.
        (await db.Database.SqlQuery<int>(
            $"""
            SELECT count(*)::int AS "Value" FROM timing_cars
            WHERE recording_id IN ({views[0].Id}, {views[1].Id}) AND snapshot_number >= {FirstLater}
            """).SingleAsync(ct)).ShouldBe(later.Count * Drivers.Length);
    }

    /// <summary>
    /// The first has recorded for hours. Then neither an upload nor a second driver who comes in may read all of that, or
    /// compare every moment with every other one.
    /// </summary>
    [Fact]
    public async Task What_is_known_is_looked_up_by_its_time_however_long_the_race_is()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var views = await StoreApartAsync(db, SampleFactory.UniqueId());
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO timing_snapshots (recording_id, snapshot_number, captured_at_utc, race_length_unit, pit_window_status, pit_window_unit, sector_starts, sector_yellows)
            SELECT {views[0].Id}, number, {Noon.AddHours(1)} + number * interval '0.5 s', 0, 0, 0, array[]::real[], array[]::boolean[]
            FROM generate_series(1000, 21000) number
            """, ct);
        await db.Database.ExecuteSqlRawAsync("ANALYZE timing_snapshots", ct);
        var plans = new PlansOfDeletes();
        await using var watched = Failing(plans);

        await new TimingRepository(watched).JoinOthersAsync(views[1].Id, ct);
        await new TimingRepository(watched).WriteAsync(views[0].Id, Later(views[0], 110, 110.5), ct);

        (await CountSessionsAsync(db, views)).ShouldBe(1);
        plans.Seen.Count.ShouldBe(2);
        foreach (var plan in plans.Seen)
        {
            plan.ShouldNotContain("Seq Scan on timing_snapshots");
            // Those of the recordings that something is deleted from, and those that are known.
            Regex.Count(plan, "Index Cond: .*recording_id = .*captured_at_utc >= .*captured_at_utc <= ").ShouldBe(2, plan);
        }

        // The upload has two moments, and Anna's recording has thousands.
        Regex.Matches(plans.Seen[1], @"actual rows=(\d+)").Select(rows => int.Parse(rows.Groups[1].Value, CultureInfo.InvariantCulture))
            .ShouldAllBe(rows => rows <= 2, plans.Seen[1]);
    }

    /// <summary>The number of the first snapshot that <see cref="Later"/> makes.</summary>
    private const int FirstLater = 500;

    /// <summary>Only the timing of these moments, which are after everything else.</summary>
    private static TimingBatch Later(View view, params double[] moments)
    {
        var last = view.Batches()[^1];
        return last with
        {
            Laps = [],
            Snapshots = [.. moments.Select((moment, index) => last.Snapshots[^1] with
            {
                SnapshotNumber = FirstLater + index, CapturedAtUtc = Noon.AddSeconds(moment + view.Ahead), SecondsRemaining = moment,
                // Entity Framework keeps an object for one snapshot only.
                Cars = [.. last.Snapshots[^1].Cars.Select(car => car with { })],
            })],
        };
    }

    /// <summary>Anna has two laps in common with each of the others, which is not enough, and four with both of them together.</summary>
    [Fact]
    public async Task Two_that_become_one_can_be_what_a_third_was_waiting_for()
    {
        await using var db = fixture.CreateContext();
        var views = await ThreeAsync(db, SampleFactory.UniqueId());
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
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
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
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var views = await ThreeAsync(db, SampleFactory.UniqueId());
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
        (await new TimingRepository(db).ListCarsAsync(views[0].Id, ct)).Single(car => car.Entry.EntryNumber == lap.EntryNumber).Entry.DisplayName.ShouldBe("Carl");
    }

    [Fact]
    public async Task Another_race_on_the_same_track_is_stored_while_one_is_being_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
        var anna = await StartAsync(db, track, new View("Anna", default));
        var others = Drivers.ToDictionary(name => name, SampleFactory.Unique);
        var bo = await StartAsync(db, track, new View("Bo", default) { Ids = others });

        // Two recordings of one session, so that a lock on the recording would not do.
        var carl = await StartAsync(db, track, new View("Carl", default, Phase: 0.2));
        foreach (var view in (View[])[anna, carl])
        {
            await SendAsync(view, view.Batches());
        }

        (await CountSessionsAsync(db, [anna, carl])).ShouldBe(1);

        await using var storing = await db.Database.BeginTransactionAsync(ct);
        (await SessionLock.TakeForRecordingAsync(db, carl.Id, ct)).ShouldNotBeNull();

        await SendAsync(bo, bo.Batches()).WaitAsync(TimeSpan.FromSeconds(20), ct);
        await DriveAsync(bo, 1).WaitAsync(TimeSpan.FromSeconds(20), ct);

        // The same session has to wait, for the timing and for a lap of the driver.
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await using var other = fixture.CreateContext();
        await Should.ThrowAsync<OperationCanceledException>(() => new TimingRepository(other).WriteAsync(anna.Id, anna.Batches()[0], patience.Token));
        using var again = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Should.ThrowAsync<OperationCanceledException>(() => new LapWriter(other).UpsertAsync(
            new LapInfo { RecordingId = anna.Id, LapNumber = 1, LapTime = TimeSpan.FromSeconds(20), IsValid = true }, again.Token));
    }

    [Fact]
    public async Task Two_become_one_only_when_nobody_writes_to_a_session_that_could_be_the_same()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var track = SampleFactory.UniqueId();
        var apart = await StoreApartAsync(db, track);
        var stranger = await StartAsync(db, track, new View("Carl", default) { Ids = Drivers.ToDictionary(name => name, SampleFactory.Unique) });

        await using (await db.Database.BeginTransactionAsync(ct))
        {
            await SessionLock.TakeForRecordingAsync(db, stranger.Id, ct);
            await using var joining = fixture.CreateContext();
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await Should.ThrowAsync<OperationCanceledException>(() => new TimingRepository(joining).JoinOthersAsync(apart[0].Id, patience.Token));
        }

        (await CountSessionsAsync(db, apart)).ShouldBe(2);
        await new TimingRepository(db).JoinOthersAsync(apart[0].Id, ct);
        (await CountSessionsAsync(db, apart)).ShouldBe(1);
    }

    /// <summary>The service stops, or the database goes away, between storing the last lap and looking for the others.</summary>
    [Theory]
    [InlineData("the batch is sent again")]
    [InlineData("the recording ends")]
    [InlineData("the service starts again")]
    [InlineData("only the search failed")]
    [InlineData("everybody looks at the same moment")]
    public async Task What_was_stored_and_not_joined_is_joined_later(string how)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var views = await StoreApartAsync(db, SampleFactory.UniqueId());
        (await CountSessionsAsync(db, views)).ShouldBe(2);

        switch (how)
        {
            case "the batch is sent again":
                await SendAsync(views[1], views[1].Batches().Last(batch => batch.Laps.Count > 0));
                break;
            case "the recording ends":
                (await new RecordingWriter(db).UpdateAsync(views[1].Id, new RecordingUpdate(Noon.AddSeconds(100)), ct)).ShouldBeTrue();
                break;
            case "the service starts again":
                await new TimingRepository(db).JoinAllAsync(since: Noon.AddHours(-1), ct);
                break;
            case "only the search failed":
                var again = views[1].Batches().Last(batch => batch.Laps.Count > 0);
                await using (var failing = Failing(new FailsToSearch()))
                {
                    (await new TimingRepository(failing).WriteAsync(views[1].Id, again, ct)).ShouldBe(0, "it is stored, so the collector must go on");
                    (await CountSessionsAsync(db, views)).ShouldBe(2);
                    await new TimingRepository(failing).JoinAllAsync(since: Noon.AddHours(-1), ct);
                }

                break;
            default:
                await Task.WhenAll(Enumerable.Range(0, 6).Select(async index =>
                {
                    await using var own = fixture.CreateContext();
                    await new TimingRepository(own).JoinOthersAsync(views[index % 2].Id, ct);
                }));
                break;
        }

        // Exactly what is stored when nothing goes wrong.
        var usual = SampleFactory.UniqueId();
        View[] expected = [await StartAsync(db, usual, new View("Anna", default, Ahead: 2)), await StartAsync(db, usual, new View("Bo", default, Ahead: -3, Phase: 0.2))];
        foreach (var view in expected)
        {
            await SendAsync(view, view.Batches());
        }

        (await DescribeAsync(db, views)).ShouldBe(await DescribeAsync(db, expected));
        (await CountSessionsAsync(db, views)).ShouldBe(1);
    }

    /// <summary>Two recordings of one race, with everything stored but the last search for each other.</summary>
    private async Task<View[]> StoreApartAsync(RaceRoomDbContext db, string track)
    {
        View[] views = [await StartAsync(db, track, new View("Anna", default, Ahead: 2)), await StartAsync(db, track, new View("Bo", default, Ahead: -3, Phase: 0.2))];
        await SendAsync(views[0], views[0].Batches());
        foreach (var batch in views[1].Batches())
        {
            await using var failing = Failing(new StopsAfterStoring());
            var storing = new TimingRepository(failing).WriteAsync(views[1].Id, batch, TestContext.Current.CancellationToken);
            await Should.ThrowAsync<TimeoutException>(() => storing);
        }

        return views;
    }

    private static Task<int> CountSessionsAsync(RaceRoomDbContext db, View[] views)
    {
        var ids = views.Select(view => view.Id).ToList();
        return db.Recordings.Where(recording => ids.Contains(recording.Id)).Select(recording => recording.SessionId).Distinct()
            .CountAsync(TestContext.Current.CancellationToken);
    }

    private RaceRoomDbContext Failing(IInterceptor interceptor) =>
        new(new DbContextOptionsBuilder<RaceRoomDbContext>().UseNpgsql(fixture.ConnectionString).AddInterceptors(interceptor).Options);

    /// <summary>The first transaction stores. The first two searches after it fail, and the ones after that work.</summary>
    private sealed class FailsToSearch : DbTransactionInterceptor
    {
        private int _started;

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref _started) is 2 or 3 ? throw new TimeoutException("no search") : new(result);
    }

    /// <summary>Asks how PostgreSQL does it, each time that snapshots are deleted. That deletes them, so it is undone.</summary>
    private sealed class PlansOfDeletes : DbCommandInterceptor
    {
        public List<string> Seen { get; } = [];

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("DELETE FROM timing_snapshots", StringComparison.Ordinal))
            {
                var statement = command.CommandText;
                command.CommandText = "EXPLAIN (ANALYZE, TIMING OFF) " + statement;
                await command.Transaction!.SaveAsync("plan", cancellationToken);
                List<string> lines = [];
                await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        lines.Add(reader.GetString(0));
                    }
                }

                await command.Transaction.RollbackAsync("plan", cancellationToken);
                command.CommandText = statement;
                Seen.Add(string.Join('\n', lines));
            }

            return result;
        }
    }

    private sealed class StopsAfterStoring : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("stored, and then nothing more");
    }

    [Fact]
    public async Task The_same_people_on_another_track_are_not_joined()
    {
        await using var db = fixture.CreateContext();
        var ids = Drivers.ToDictionary(name => name, SampleFactory.Unique);
        View[] views =
        [
            await StartAsync(db, SampleFactory.UniqueId(), new View("Anna", default) { Ids = ids }),
            await StartAsync(db, SampleFactory.UniqueId(), new View("Bo", default) { Ids = ids }),
        ];
        foreach (var view in views)
        {
            await SendAsync(view, view.Batches());
        }

        (await DescribeAsync(db, views)).Split('\n').Count(line => line.StartsWith("session", StringComparison.Ordinal)).ShouldBe(2);
    }
}
