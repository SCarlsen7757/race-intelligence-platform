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
            .ShouldBe([new { Name = "Dan", LastSeenAt = Noon }, new { Name = "Danny", LastSeenAt = Noon.AddDays(2) }]);
        // What was seen then is kept, because two recordings of one session have that in common.
        (await db.SessionEntries.Where(entry => entry.DriverId == first.Ids[1]).Select(entry => entry.DisplayName).Order()
            .ToListAsync(TestContext.Current.CancellationToken)).ShouldBe(["Eve", "Evelyn"]);
    }

    [Fact]
    public async Task Cars_without_an_id_have_a_name_and_nothing_else_even_that_of_somebody_who_is_known()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var me = SampleFactory.Unique("me");
        var recording = await RecordAsync(Noon, "Dan", me);

        await TimeAsync(recording, Noon, ("Dan", me), ("Dan", null), ("Computer", null));

        var read = await ReadAsync(recording);
        read.Names.ShouldBe(["Dan", "Dan", "Computer"]);
        read.Ids[0].ShouldNotBeNull();
        read.Ids.Skip(1).ShouldBe([null, null]);
    }

    /// <summary>A driver can join a session before the game has their id.</summary>
    [Fact]
    public async Task An_id_that_becomes_known_later_is_added_and_one_that_is_missing_later_is_kept()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (me, other) = (SampleFactory.Unique("me"), SampleFactory.Unique("other"));
        var recording = await RecordAsync(Noon, "Dan", me);

        await TimeAsync(recording, Noon, ("Dan", me), ("Eve", null));
        await TimeAsync(recording, Noon.AddMinutes(1), ("Dan", null), ("Eve", other));
        await TimeAsync(recording, Noon.AddMinutes(2), ("Dan", null), ("Eve", null));

        (await ReadAsync(recording)).Ids.ShouldAllBe(id => id != null);
    }

    [Fact]
    public async Task Driving_offline_is_still_the_same_driver_before_and_after_the_id_is_known()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (me, uploader) = (SampleFactory.Unique("me"), Guid.CreateVersion7());

        var before = await RecordAsync(Noon, "Dan", simDriverId: null, uploader);
        (await ReadAsync(before)).RecorderId.ShouldBeNull();
        var online = await RecordAsync(Noon.AddDays(1), "Dan", me, uploader);
        var after = await RecordAsync(Noon.AddDays(2), "Dan", simDriverId: null, uploader);
        // The same name by somebody else, and another name by the same uploader.
        var stranger = await RecordAsync(Noon.AddDays(2), "Dan", simDriverId: null, Guid.CreateVersion7());
        var guest = await RecordAsync(Noon.AddDays(2), "Eve", simDriverId: null, uploader);

        var id = (await ReadAsync(online)).RecorderId.ShouldNotBeNull();
        (await ReadAsync(before)).RecorderId.ShouldBe(id);
        (await ReadAsync(after)).RecorderId.ShouldBe(id);
        (await ReadAsync(stranger)).ShouldSatisfyAllConditions(read => read.RecorderId.ShouldBeNull(), read => read.Recorder.ShouldBe("Dan"));
        (await ReadAsync(guest)).ShouldSatisfyAllConditions(read => read.RecorderId.ShouldBeNull(), read => read.Recorder.ShouldBe("Eve"));
    }

    /// <summary>In whichever order they are uploaded.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Offline_it_is_nobody_when_two_who_use_one_key_have_the_name(int offlineIs)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var uploader = Guid.CreateVersion7();
        List<string?> ids = [SampleFactory.Unique("one"), SampleFactory.Unique("two")];
        ids.Insert(offlineIs, null);
        List<Guid> recordings = [];
        foreach (var id in ids)
        {
            recordings.Add(await RecordAsync(Noon, "Dan", id, uploader));
        }

        (await ReadAsync(recordings[offlineIs])).RecorderId.ShouldBeNull();
    }

    /// <summary>The name has to be one that this uploader has recorded.</summary>
    [Fact]
    public async Task Offline_it_is_not_somebody_who_only_had_the_name_elsewhere()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (anna, uploader) = (SampleFactory.Unique("anna"), Guid.CreateVersion7());
        await RecordAsync(Noon, "Anna", anna, uploader);
        await RecordAsync(Noon.AddDays(1), "Beth", anna, Guid.CreateVersion7());

        (await ReadAsync(await RecordAsync(Noon.AddDays(2), "Beth", simDriverId: null, uploader))).RecorderId.ShouldBeNull();
        (await ReadAsync(await RecordAsync(Noon.AddDays(2), "Anna ", simDriverId: null, uploader))).Recorder.ShouldBe("Beth", "she is called that now");
    }

    /// <summary>What the game says goes before what the name suggests, also when it says it later.</summary>
    [Fact]
    public async Task An_id_that_only_the_timing_has_is_that_of_the_recording()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (one, two, uploader) = (SampleFactory.Unique("one"), SampleFactory.Unique("two"), Guid.CreateVersion7());
        var known = await RecordAsync(Noon, "Dan", one, uploader);
        var recording = await RecordAsync(Noon.AddDays(1), "Dan", simDriverId: null, uploader);
        (await ReadAsync(recording)).RecorderId.ShouldBe((await ReadAsync(known)).RecorderId.ShouldNotBeNull());

        await TimeAsync(recording, Noon.AddDays(1), ("Dan", two));

        var read = await ReadAsync(recording);
        read.RecorderId.ShouldNotBeNull().ShouldNotBe((await ReadAsync(known)).RecorderId!.Value);
        read.Ids.ShouldBe([read.RecorderId]);
    }

    [Fact]
    public async Task Somebody_without_a_name_has_none_until_one_is_seen()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var me = SampleFactory.Unique("me");
        var recording = await RecordAsync(Noon, name: null, me);

        (await ReadAsync(recording)).ShouldSatisfyAllConditions(read => read.RecorderId.ShouldNotBeNull(), read => read.Recorder.ShouldBeNull());
        await RecordAsync(Noon.AddDays(1), "Dan", me);
        (await ReadAsync(recording)).Recorder.ShouldBe("Dan");
    }

    [Fact]
    public async Task A_computer_driver_is_the_same_one_in_every_race()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var (me, computer) = (SampleFactory.Unique("me"), SampleFactory.Unique("ai:Computer"));
        List<Guid?> drivers = [];
        foreach (var at in new[] { Noon, Noon.AddDays(1) })
        {
            var recording = await RecordAsync(at, "Me", me);
            await TimeAsync(recording, at, ("Me", me), ("Computer", computer));
            drivers.Add((await ReadAsync(recording)).Ids[1]);
        }

        drivers[0].ShouldNotBeNull().ShouldBe(drivers[1]!.Value);
        await using var db = fixture.CreateContext();
        (await db.Drivers.Where(driver => driver.SimDriverId == me || driver.SimDriverId == computer).OrderBy(driver => driver.CreatedAt)
            .Select(driver => driver.IsComputer).ToListAsync(TestContext.Current.CancellationToken)).ShouldBe([false, true]);
    }

    /// <summary>Two collectors in one lobby begin at the same moment, and see everybody in another order.</summary>
    [Fact]
    public async Task Uploads_at_the_same_time_give_each_driver_once_and_do_not_get_stuck()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var field = Enumerable.Range(0, 30).Select(number => (Name: $"Driver {number}", Id: (string?)SampleFactory.Unique("driver"))).ToArray();
        var recordings = await Task.WhenAll(field.Take(8).Select(driver => RecordAsync(Noon, driver.Name, SampleFactory.Unique("recorder"))));

        await Task.WhenAll(recordings.Select((recording, number) =>
            TimeAsync(recording, Noon, [(field[number].Name, null), .. field.OrderBy(driver => HashCode.Combine(driver.Id, number))])));

        await using var db = fixture.CreateContext();
        var ids = field.Select(driver => driver.Id!).ToList();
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

    private async Task<Guid> RecordAsync(DateTimeOffset at, string? name, string? simDriverId, Guid? uploader = null)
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
                SimDriverId = simDriverId!,
            },
            schemaVersion: 1, new RecordingUploader(uploader ?? Guid.CreateVersion7(), DriverMismatch: false), TestContext.Current.CancellationToken);
        created.Value.ShouldBeOfType<RecordingCreated>();
        return id;
    }

    /// <summary>The own car first. A second time it is a minute later, and the same cars.</summary>
    private async Task TimeAsync(Guid recording, DateTimeOffset at, params (string Name, string? SimDriverId)[] field)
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

    private async Task<(List<string> Names, List<Guid?> Ids, string? Recorder, Guid? RecorderId)> ReadAsync(Guid recording)
    {
        await using var db = fixture.CreateContext();
        var stored = await SampleFactory.ReadRecordingAsync(db, recording);
        var cars = await new TimingRepository(db).ListCarsAsync(stored.SessionId, TestContext.Current.CancellationToken);
        return ([.. cars.Select(car => car.Entry.DisplayName)], [.. cars.Select(car => car.Entry.DriverId)], stored.DriverName, stored.DriverId);
    }
}
