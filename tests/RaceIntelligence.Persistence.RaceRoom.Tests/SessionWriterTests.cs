using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class SessionWriterTests(PostgresFixture fixture)
{
    [Fact]
    public async Task A_repeated_create_reports_that_the_session_was_already_stored()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        (await CreateAsync(session, ct)).ShouldBeOfType<SessionCreated>();
        (await CreateAsync(session, ct)).ShouldBeOfType<SessionAlreadyExists>();
    }

    [Fact]
    public async Task Concurrent_creates_store_one_session_and_none_of_them_fails()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CreateAsync(session, ct)));

        results.Count(result => result is SessionCreated).ShouldBe(1);
        results.Count(result => result is SessionAlreadyExists).ShouldBe(7);
        await using var db = fixture.CreateContext();
        (await db.Tracks.CountAsync(t => t.Name == session.TrackName, ct)).ShouldBe(1);
        (await db.Drivers.CountAsync(d => d.SimDriverId == session.SimDriverId, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task A_code_that_does_not_fit_is_refused_and_stores_nothing()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession() with { TyreWearRate = short.MaxValue + 1 };

        (await CreateAsync(session, ct)).ShouldBe(
            new SessionValueOutOfRange("TyreWearRate", short.MaxValue + 1, short.MinValue, short.MaxValue));

        await using var db = fixture.CreateContext();
        (await db.Tracks.CountAsync(t => t.Name == session.TrackName, ct)).ShouldBe(0);
    }

    [Fact]
    public async Task An_update_changes_only_the_values_that_are_set()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession() with { Extras = SampleFactory.NonTrivialExtras() };
        await CreateAsync(session, ct);
        var endedAt = session.StartedAtUtc.AddMinutes(20);

        await using var db = fixture.CreateContext();
        (await new SessionWriter(db).UpdateAsync(session.SessionId, new SessionUpdate(endedAt, null), ct)).ShouldBeTrue();
        (await new SessionWriter(db).UpdateAsync(Guid.CreateVersion7(), new SessionUpdate(endedAt, null), ct)).ShouldBeFalse();

        await using var check = fixture.CreateContext();
        var stored = await Ef.SingleAsync(check.Sessions, s => s.Id == session.SessionId, ct);
        stored.EndedAt.ShouldBe(endedAt);
        stored.Extras.GetProperty("pushToPass").GetProperty("usesRemaining").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task A_stored_session_reads_back_with_its_names_and_laps()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        await CreateAsync(session, ct);
        var lap = new LapInfo { SessionId = session.SessionId, LapNumber = 1, LapTime = TimeSpan.FromSeconds(92.5), IsValid = true };

        await using var db = fixture.CreateContext();
        (await new LapWriter(db).UpsertAsync(lap, ct)).ShouldBeTrue();
        var reader = new SessionReadRepository(db);

        (await reader.FindAsync(session.SessionId, ct)).ShouldBe(new StoredSession
        {
            SessionId = session.SessionId,
            StartedAtUtc = session.StartedAtUtc,
            DriverName = session.PlayerName,
            PlayerName = session.PlayerName,
            TrackName = session.TrackName,
            LayoutName = session.LayoutName,
            CarName = session.CarName,
            SessionType = session.SessionType,
            FuelUsageRate = session.FuelUsageRate,
            TyreWearRate = session.TyreWearRate,
            LapCount = 1,
            SampleCount = 0,
        });
        (await reader.ListLapsAsync(session.SessionId, ct)).ShouldBe([lap]);
    }

    private async Task<object?> CreateAsync(SessionInfo session, CancellationToken ct)
    {
        await using var db = fixture.CreateContext();
        return (await new SessionWriter(db).CreateAsync(session, schemaVersion: 1, ct)).Value;
    }

    private static SessionInfo NewSession() => new()
    {
        SessionId = Guid.CreateVersion7(),
        GameVersion = SampleFactory.UniqueGameVersion(),
        Capabilities = SimCapabilities.TyreWear,
        TrackName = SampleFactory.Unique("track"),
        LayoutName = "Grand Prix",
        SessionType = SessionType.Race,
        // Whole seconds, because Postgres keeps microseconds and .NET keeps more.
        StartedAtUtc = new DateTimeOffset(2026, 8, 20, 18, 0, 0, TimeSpan.Zero),
        PlayerName = SampleFactory.Unique("driver"),
        SimDriverId = SampleFactory.Unique("sim-driver"),
        CarName = "Test Car",
        SimCarId = SampleFactory.Unique("sim-car"),
        FuelUsageRate = 1,
        TyreWearRate = 4,
        Extras = SampleFactory.EmptyObject(),
    };
}
