using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Each in a database of its own, because the list changes rows that every other test could use.</summary>
[Collection(PostgresCollection.Name)]
public sealed class ContentListTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Everything_in_the_list_is_stored_and_a_second_start_changes_nothing()
    {
        await using var db = await fixture.CreateEmptyDatabaseAsync();
        var list = PostgresFixture.List;

        (await ContentList.ImportAsync(db, list, Ct)).ShouldBeGreaterThan(10_000);

        (await db.Tracks.CountAsync(Ct)).ShouldBe(Count("tracks"));
        (await db.TrackLayouts.CountAsync(layout => layout.TrackId != null, Ct)).ShouldBe(Count("layouts"));
        (await db.CarClasses.CountAsync(Ct)).ShouldBe(Count("classes"));
        (await db.Manufacturers.CountAsync(Ct)).ShouldBe(Count("manufacturers"));
        (await db.Cars.CountAsync(car => car.DefaultLiveryId != null, Ct)).ShouldBe(Count("cars"));
        (await db.Teams.CountAsync(Ct)).ShouldBe(Count("teams"));
        (await db.Liveries.CountAsync(livery => livery.CarId != null && livery.TeamId != null, Ct)).ShouldBe(Count("liveries"));
        var seats = list.GetProperty("liveries").EnumerateObject().SelectMany(livery => livery.Value.GetProperty("drivers").EnumerateArray()).ToList();
        (await db.LiveryDrivers.CountAsync(Ct)).ShouldBe(seats.Count);
        (await db.ListedDrivers.CountAsync(Ct)).ShouldBe(seats.DistinctBy(driver => driver.GetProperty("Id").GetInt32()).Count());

        (await db.Cars.SingleAsync(car => car.Id == "12771", Ct)).Name.ShouldBe("Lamborghini Huracán GT3 EVO II");
        (await db.Cars.Select(car => car.Name!).ToListAsync(Ct)).ShouldAllBe(name => name == name.Trim());

        (await ContentList.ImportAsync(db, list, Ct)).ShouldBe(0);

        int Count(string part) => list.GetProperty(part).EnumerateObject().Count();
    }

    [Fact]
    public async Task What_the_developer_changed_is_changed_and_nothing_is_deleted()
    {
        await using var db = await fixture.CreateEmptyDatabaseAsync();
        await ContentList.ImportAsync(db, PostgresFixture.List, Ct);

        var newer = Changed(list =>
        {
            list["cars"]!["12405"]!["Name"] = "Ferrari 296 GT3 Evo";
            list["liveries"]!["12472"]!["drivers"] = new JsonArray();
            list["teams"]!.AsObject().Remove("12475");
            list["tracks"]!["9472"]!["Name"] = "Brands Hatch";
            list["layouts"]!["9473"]!["Name"] = "GP";
            list["tracks"]!["1670"]!["Name"] = "Monza";
            list["layouts"]!["1671"]!["Name"] = "GP";
        });
        // Somebody drove here, so it has the game's name already.
        await RecordAsync(db, Session() with { SimTrackId = "9472", SimLayoutId = "9473", TrackName = "Brands Hatch Grand Prix", LayoutName = "Long" });
        var seats = await db.LiveryDrivers.CountAsync(driver => driver.LiveryId == "12472", Ct);

        (await ContentList.ImportAsync(db, newer, Ct)).ShouldBe(3 + seats, "a car, a track, a layout and the names on a livery");
        (await ContentList.ImportAsync(db, newer, Ct)).ShouldBe(0);

        (await db.Cars.AsNoTracking().SingleAsync(car => car.Id == "12405", Ct)).Name.ShouldBe("Ferrari 296 GT3 Evo");
        (await db.LiveryDrivers.CountAsync(driver => driver.LiveryId == "12472", Ct)).ShouldBe(0);
        (await db.Teams.CountAsync(team => team.Id == 12475, Ct)).ShouldBe(1);
        (await db.TrackLayouts.Where(layout => layout.Id == 9473 || layout.Id == 1671).OrderBy(layout => layout.Id)
            .Select(layout => layout.Track!.Name + ", " + layout.Name).ToListAsync(Ct)).ShouldBe(["Monza, GP", "Brands Hatch Grand Prix, Long"]);
    }

    [Fact]
    public async Task What_an_upload_left_out_is_filled_in_by_the_next_and_not_changed_by_it()
    {
        await using var db = fixture.CreateContext();
        var (car, layout, track) = (SampleFactory.UniqueId(), SampleFactory.UniqueId(), SampleFactory.UniqueId());

        var first = await RecordAsync(db, Session() with { SimCarId = car, SimLayoutId = layout });
        (await FindAsync(db, first)).TrackName.ShouldBeNull();
        await RecordAsync(db, Session() with { SimCarId = car, SimLayoutId = layout, SimTrackId = track, SimCarClassId = "1703", SimManufacturerId = "10395" });
        await RecordAsync(db, Session() with { SimCarId = car, SimLayoutId = layout, SimTrackId = SampleFactory.UniqueId(), SimCarClassId = "13129" });

        (await FindAsync(db, first)).TrackName.ShouldBe("Track");
        var stored = await db.Cars.AsNoTracking().SingleAsync(one => one.Id == car, Ct);
        (stored.CarClassId, stored.ManufacturerId).ShouldBe((1703, 10395));
    }

    /// <summary>RaceRoom gets new cars and tracks before the list here does.</summary>
    [Fact]
    public async Task What_is_not_in_the_list_is_stored_without_a_name_and_the_next_list_gives_it_one()
    {
        await using var db = await fixture.CreateEmptyDatabaseAsync();
        await ContentList.ImportAsync(
            db, Changed(list =>
            {
                foreach (var (part, id) in ((string, string)[])[("cars", "12405"), ("cars", "13169"), ("classes", "13129"), ("tracks", "9472"), ("layouts", "9473")])
                {
                    list[part]!.AsObject().Remove(id);
                }

                foreach (var livery in list["liveries"]!.AsObject().Where(livery => (int)livery.Value!["Car"]! is 12405 or 13169).ToList())
                {
                    list["liveries"]!.AsObject().Remove(livery.Key);
                }

                foreach (var car in list["cars"]!.AsObject().Where(car => (int)car.Value!["Class"]! == 13129).ToList())
                {
                    list["liveries"]!.AsObject().Where(livery => (int)livery.Value!["Car"]! == int.Parse(car.Key)).ToList()
                        .ForEach(livery => list["liveries"]!.AsObject().Remove(livery.Key));
                    list["cars"]!.AsObject().Remove(car.Key);
                }
            }), Ct);

        // One comes with the recording, and the other only with the timing.
        var id = await RecordAsync(db, Session() with { SimCarId = "12405", SimCarClassId = "1703", SimLiveryId = "12472", SimTrackId = "9472", SimLayoutId = "9473", TrackName = "Brands Hatch Grand Prix" });
        await TimeAsync(db, id, Entry(0) with { SimCarId = "12405", SimCarClassId = "1703", SimLiveryId = "12472" }, Entry(1) with { SimCarId = "13169", SimCarClassId = "13129", SimLiveryId = "13170" });

        var before = await new TimingRepository(db).ListCarsAsync(id, Ct);
        before.Select(car => (car.Entry.SimCarId, car.Entry.SimCarClassId, car.Entry.SimLiveryId)).ShouldBe([("12405", "1703", "12472"), ("13169", "13129", "13170")]);
        (await FindAsync(db, id)).Recordings.ShouldHaveSingleItem().CarName.ShouldBeNull();

        await ContentList.ImportAsync(db, PostgresFixture.List, Ct);
        db.ChangeTracker.Clear();

        var after = await FindAsync(db, id);
        after.Recordings.ShouldHaveSingleItem().CarName.ShouldBe("Ferrari 296 GT3");
        (after.TrackName, after.LayoutId).ShouldBe(("Brands Hatch Grand Prix", "9473"), "the name that the game gives stays");
        (await db.Cars.AsNoTracking().SingleAsync(car => car.Id == "13169", Ct)).Name.ShouldBe("Porsche 963");
        (await ContentList.ImportAsync(db, PostgresFixture.List, Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task Two_collectors_that_send_the_same_unknown_cars_at_once_are_both_stored()
    {
        await using var db = await fixture.CreateEmptyDatabaseAsync();
        var ids = Enumerable.Range(0, 20).Select(_ => SampleFactory.UniqueId()).ToArray();
        // The list learns the same cars at that moment.
        var list = Changed(list =>
        {
            foreach (var id in ids)
            {
                list["cars"]![id] = new JsonObject
                {
                    ["Id"] = int.Parse(id), ["Name"] = $"Car {id}", ["Class"] = 1703, ["CarManufacturer"] = 10395, ["DefaultLivery"] = 12472,
                };
            }
        });

        // All at once, and in an order that differs. Each on a layout of its own, because those on the same wait for each other.
        var recordings = await Task.WhenAll(Enumerable.Range(0, 6).Select(async number =>
        {
            await using var own = fixture.CreateContextFor(db);
            var cars = number % 2 == 0 ? ids : [.. ids.Reverse()];
            var id = await RecordAsync(own, Session() with { SimCarId = cars[0], SimCarClassId = "2000001", SimLayoutId = $"{2000010 + number}" });
            await TimeAsync(own, id, [.. cars.Select((car, entry) => Entry(entry) with { SimCarId = car, SimCarClassId = "2000001", SimManufacturerId = "2000003", SimLiveryId = car, SimDriverId = $"{number}-{entry}" })]);
            return id;
        }).Append(ImportAsync()));

        foreach (var id in recordings.Where(id => id != Guid.Empty))
        {
            (await new TimingRepository(db).ListCarsAsync(id, Ct)).Select(car => car.Entry.SimCarId).ShouldBe(ids, ignoreOrder: true);
        }

        (await db.Cars.CountAsync(car => car.CarClassId == 1703 && car.ManufacturerId == 10395 && ids.Contains(car.Id) && car.Name != null, Ct)).ShouldBe(20);

        async Task<Guid> ImportAsync()
        {
            await using var own = fixture.CreateContextFor(db);
            await ContentList.ImportAsync(own, list, Ct);
            return Guid.Empty;
        }
    }

    [Fact]
    public async Task A_class_that_the_list_has_otherwise_is_written_in_the_log()
    {
        using var log = new ListLog();
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(log));
        await using var db = await fixture.CreateEmptyDatabaseAsync(factory);
        await ContentList.ImportAsync(db, PostgresFixture.List, Ct);

        await RecordAsync(db, Session() with { SimCarId = "12405", SimCarClassId = "1703", SimManufacturerId = "10395" });
        log.Warnings.ShouldBeEmpty();
        await RecordAsync(db, Session() with { SimCarId = "12405", SimCarClassId = "13129" });

        log.Warnings.ShouldHaveSingleItem().ShouldContain("car 12405 in class 1703");
    }

    /// <summary>Nobody can say which layout it is, but the drive is kept.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("-1")]
    [InlineData("nowhere")]
    public async Task A_session_without_a_usable_id_is_stored_without_a_track(string? wrong)
    {
        await using var db = fixture.CreateContext();

        var id = await RecordAsync(db, Session() with { SimLayoutId = wrong, SimTrackId = wrong, SimCarId = wrong, SimLiveryId = wrong });

        var stored = await FindAsync(db, id);
        (stored.LayoutId, stored.TrackName, stored.LayoutLengthMeters).ShouldBe((null, null, 3900));
        stored.Recordings.ShouldHaveSingleItem().CarName.ShouldBeNull();
    }

    private static SessionInfo Session() => new()
    {
        RecordingId = Guid.CreateVersion7(),
        GameVersion = SampleFactory.UniqueGameVersion(),
        TrackName = "Track",
        LayoutName = "Layout",
        SimLayoutId = "9473",
        LayoutLengthMeters = 3900,
        SessionType = SessionType.Race,
        StartedAtUtc = Noon,
        PlayerName = "Me",
        SimDriverId = SampleFactory.Unique("me"),
    };

    private static SessionEntry Entry(int number) => new()
    {
        EntryNumber = number, DisplayName = $"Driver {number}", SimDriverId = $"content {number}", FirstSeenAtUtc = Noon, LastSeenAtUtc = Noon,
    };

    private static async Task<Guid> RecordAsync(RaceRoomDbContext db, SessionInfo session)
    {
        var created = await new RecordingWriter(db).CreateAsync(
            session, schemaVersion: 1, new RecordingUploader(Guid.CreateVersion7(), DriverMismatch: false), Ct);
        created.Value.ShouldBeOfType<RecordingCreated>();
        db.ChangeTracker.Clear();
        return session.RecordingId;
    }

    private static async Task TimeAsync(RaceRoomDbContext db, Guid recording, params SessionEntry[] entries)
    {
        await new TimingRepository(db).WriteAsync(
            recording, new TimingBatch(entries, [new TimingSnapshot { SnapshotNumber = 0, CapturedAtUtc = Noon, Cars = [] }], [], []), Ct);
        db.ChangeTracker.Clear();
    }

    private static async Task<StoredSession> FindAsync(RaceRoomDbContext db, Guid id) =>
        (await new SessionReadRepository(db).FindAsync(id, Ct)).ShouldNotBeNull();

    private static JsonElement Changed(Action<JsonNode> change)
    {
        var list = JsonNode.Parse(PostgresFixture.List.GetRawText())!;
        change(list);
        return JsonSerializer.SerializeToElement(list);
    }

    private sealed class ListLog : ILoggerProvider, ILogger
    {
        public List<string> Warnings { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel) && state?.ToString()?.StartsWith("RaceRoom's list", StringComparison.Ordinal) == true)
            {
                Warnings.Add(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }
}
