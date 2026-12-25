using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Who drove, by the simulator's id, and what they are called now.</summary>
[Collection(PostgresCollection.Name)]
public sealed class DriverResolutionTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Noon = new(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The same whether it was recorded with timing or not.</summary>
    [Fact]
    public async Task Every_session_shows_the_newest_name_also_when_an_older_one_is_uploaded_last()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (me, other) = (SampleFactory.Unique("me"), SampleFactory.Unique("other"));

        var newest = await RecordAsync(Noon.AddDays(2), "Danny", me);
        await TimeAsync(newest, Noon.AddDays(2), ("Danny", me), ("Eve", other));
        var oldest = await RecordAsync(Noon, "Dan", me);
        await TimeAsync(oldest, Noon, ("Dan", me), ("Evelyn", other));

        var (first, second) = (await ReadAsync(newest), await ReadAsync(oldest));
        first.Names.ShouldBe(["Danny", "Eve"]);
        second.Names.ShouldBe(["Danny", "Eve"]);
        first.Recorder.ShouldBe("Danny");
        second.Recorder.ShouldBe("Danny");
        second.Ids.ShouldBe(first.Ids);
        first.Ids.Distinct().Count().ShouldBe(2);

        await using var db = fixture.CreateContext();
        (await db.DriverNames.Where(name => name.DriverId == first.Ids[0]).OrderBy(name => name.Name)
                .Select(name => new { name.Name, name.LastSeenAt }).ToListAsync(TestContext.Current.CancellationToken))
            .ShouldBe([new { Name = "Dan", LastSeenAt = Noon.AddMinutes(1) }, new { Name = "Danny", LastSeenAt = Noon.AddDays(2).AddMinutes(1) }]);
    }

    /// <summary>The collector's numbers say which car it is, so another id for one that is known would be a mistake.</summary>
    [Fact]
    public async Task A_car_keeps_its_driver_whatever_is_uploaded_later()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (me, eve, other) = (SampleFactory.Unique("me"), SampleFactory.Unique("eve"), SampleFactory.Unique("other"));
        var recording = await RecordAsync(Noon, "Dan", me);

        // Not even the first timing has a say about the own car.
        await TimeAsync(recording, Noon, ("Dan", other), ("Eve", eve));
        var before = await ReadAsync(recording);
        await TimeAsync(recording, Noon.AddMinutes(1), ("Dan", me), ("Bo", other));

        var read = await ReadAsync(recording);
        read.Ids.ShouldBe(before.Ids);
        read.Names.ShouldBe(["Dan", "Eve"]);
        await using var db = fixture.CreateContext();
        (await db.Drivers.Where(driver => read.Ids.Contains(driver.Id)).Select(driver => driver.SimDriverId).ToListAsync(TestContext.Current.CancellationToken))
            .ShouldBe([me, eve], ignoreOrder: true);
        (await db.Drivers.AnyAsync(driver => driver.SimDriverId == other, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    /// <summary>The recording can begin before the game has the name.</summary>
    [Fact]
    public async Task A_name_that_comes_later_is_noted_for_whoever_has_none()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var recording = await RecordAsync(Noon, name: null, SampleFactory.Unique("me"));

        await TimeAsync(recording, Noon, ("", "ignored"), ("", SampleFactory.Unique("other")));
        (await ReadAsync(recording)).Names.ShouldBe(["Unknown driver", "Unknown driver"]);
        await TimeAsync(recording, Noon.AddMinutes(1), ("Dan", "ignored"), ("Eve", "ignored"));
        (await ReadAsync(recording)).Names.ShouldBe(["Dan", "Eve"]);

        // Once there is one, only another session can bring a new one.
        await TimeAsync(recording, Noon.AddMinutes(2), ("Danny", "ignored"), ("Evelyn", "ignored"));
        (await ReadAsync(recording)).Names.ShouldBe(["Dan", "Eve"]);
    }

    [Fact]
    public async Task Somebody_without_a_name_has_none_until_one_is_seen()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var me = SampleFactory.Unique("me");
        var recording = await RecordAsync(Noon, name: null, me);

        (await ReadAsync(recording)).Recorder.ShouldBe("Unknown driver");
        await RecordAsync(Noon.AddDays(1), "Dan", me);
        (await ReadAsync(recording)).Recorder.ShouldBe("Dan");
    }

    [Fact]
    public async Task A_computer_driver_is_the_same_one_in_every_race()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (me, computer) = (SampleFactory.Unique("me"), SampleFactory.Unique("ai:Computer"));
        List<Guid> drivers = [];
        foreach (var at in new[] { Noon, Noon.AddDays(1) })
        {
            var recording = await RecordAsync(at, "Me", me);
            await TimeAsync(recording, at, ("Me", me), ("Computer", computer));
            drivers.Add((await ReadAsync(recording)).Ids[1]);
        }

        drivers[0].ShouldBe(drivers[1]);
        await using var db = fixture.CreateContext();
        (await db.Drivers.Where(driver => driver.SimDriverId == me || driver.SimDriverId == computer).OrderBy(driver => driver.CreatedAt)
            .Select(driver => driver.IsComputer).ToListAsync(TestContext.Current.CancellationToken)).ShouldBe([false, true]);
    }

    /// <summary>Two collectors in one lobby begin at the same moment, and see everybody in another order.</summary>
    [Fact]
    public async Task Uploads_at_the_same_time_give_each_driver_once_and_do_not_get_stuck()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var field = Enumerable.Range(0, 30).Select(number => (Name: $"Driver {number}", Id: SampleFactory.Unique("driver"))).ToArray();
        var recordings = await Task.WhenAll(field.Take(8).Select(driver => RecordAsync(Noon, driver.Name, driver.Id)));

        await Task.WhenAll(recordings.Select((recording, number) =>
            TimeAsync(recording, Noon, [field[number], .. field.Where(driver => driver != field[number]).OrderBy(driver => HashCode.Combine(driver.Id, number))])));

        await using var db = fixture.CreateContext();
        var ids = field.Select(driver => driver.Id).ToList();
        (await db.Drivers.CountAsync(driver => ids.Contains(driver.SimDriverId), TestContext.Current.CancellationToken)).ShouldBe(30);
    }

    /// <summary>A computer whose clock is a year ahead would otherwise decide on the name for a year.</summary>
    [Fact]
    public async Task A_name_from_the_future_does_not_stay_the_newest()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var me = SampleFactory.Unique("me");
        await RecordAsync(DateTimeOffset.UtcNow.AddYears(1), "Dan", me);

        (await ReadAsync(await RecordAsync(DateTimeOffset.UtcNow.AddYears(1), "Danny", me))).Recorder.ShouldBe("Danny");
    }

    private async Task<Guid> RecordAsync(DateTimeOffset at, string? name, string simDriverId)
    {
        await using var db = fixture.CreateContext();
        var id = Guid.CreateVersion7();
        var created = await new RaceRoomRecordingWriter(db).CreateAsync(
            new SessionInfo
            {
                RecordingId = id,
                GameVersion = SampleFactory.UniqueGameVersion(),
                Capabilities = SimCapabilities.None,
                TrackName = SampleFactory.Unique("track"),
                LayoutName = "Grand Prix",
                SessionType = SessionType.Race,
                StartedAtUtc = at,
                PlayerName = name,
                SimDriverId = simDriverId,
            },
            schemaVersion: 1, new RecordingUploader(Guid.CreateVersion7(), DriverMismatch: false), TestContext.Current.CancellationToken);
        created.Value.ShouldBeOfType<RecordingCreated>();
        return id;
    }

    /// <summary>The own car first. A second time it is a minute later, and the same cars.</summary>
    private async Task TimeAsync(Guid recording, DateTimeOffset at, params (string Name, string SimDriverId)[] field)
    {
        await using var db = fixture.CreateContext();
        var number = (await db.Recordings.SingleAsync(one => one.Id == recording)).LastSnapshotNumber + 1 ?? 0;
        await new TimingRepository(db).WriteAsync(
            recording,
            new TimingBatch(
                [.. field.Select((driver, car) => new SessionEntry
                {
                    EntryNumber = car, DisplayName = driver.Name, SimDriverId = driver.SimDriverId, IsComputer = driver.Name == "Computer", FirstSeenAtUtc = at, LastSeenAtUtc = at.AddMinutes(1),
                    // Only the server knows this one.
                    DriverId = Guid.CreateVersion7(),
                })],
                [new TimingSnapshot { SnapshotNumber = number, CapturedAtUtc = at.AddMinutes(1), Cars = [] }],
                [], []),
            TestContext.Current.CancellationToken);
    }

    private async Task<(List<string> Names, List<Guid> Ids, string Recorder)> ReadAsync(Guid recording)
    {
        await using var db = fixture.CreateContext();
        var stored = await SampleFactory.ReadRecordingAsync(db, recording);
        var cars = await new TimingRepository(db).ListCarsAsync(stored.SessionId, TestContext.Current.CancellationToken);
        return ([.. cars.Select(car => car.Entry.DisplayName)], [.. cars.Select(car => car.Entry.DriverId)], stored.DriverName);
    }
}
