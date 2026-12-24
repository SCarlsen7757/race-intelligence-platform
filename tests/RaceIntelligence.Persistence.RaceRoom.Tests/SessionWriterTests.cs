using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;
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
        var session = NewSession() with { Details = RaceRoomDetails.ToJson(new RaceRoomSessionDetails { TyreWearRate = short.MaxValue + 1 }) };

        (await CreateAsync(session, ct)).ShouldBe(
            new SessionValueOutOfRange("TyreWearRate", short.MaxValue + 1, short.MinValue, short.MaxValue));

        await using var db = fixture.CreateContext();
        (await db.Tracks.CountAsync(t => t.Name == session.TrackName, ct)).ShouldBe(0);
    }

    [Fact]
    public async Task An_update_changes_only_the_end_time()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession() with { Details = SampleFactory.NonTrivialDetails() };
        await CreateAsync(session, ct);
        var endedAt = session.StartedAtUtc.AddMinutes(20);

        await using var db = fixture.CreateContext();
        (await new RaceRoomSessionWriter(db).UpdateAsync(session.RecordingId, new SessionUpdate(endedAt), ct)).ShouldBeTrue();
        (await new RaceRoomSessionWriter(db).UpdateAsync(Guid.CreateVersion7(), new SessionUpdate(endedAt), ct)).ShouldBeFalse();

        await using var check = fixture.CreateContext();
        var stored = await Ef.SingleAsync(check.Sessions, s => s.Id == session.RecordingId, ct);
        stored.EndedAt.ShouldBe(endedAt);
        stored.Details.ShouldNotBeNull().GetProperty("pushToPass").GetProperty("usesRemaining").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task A_stored_session_reads_back_with_its_names_and_laps()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        await CreateAsync(session, ct);
        var lap = new LapInfo { RecordingId = session.RecordingId, LapNumber = 1, LapTime = TimeSpan.FromSeconds(92.5), IsValid = true, Details = RaceRoomDetails.ToJson(new RaceRoomLapDetails(2.5f)) };

        await using var db = fixture.CreateContext();
        (await new LapWriter(db).UpsertAsync(lap, ct)).Value.ShouldBeOfType<LapRecorded>();
        var reader = new SessionReadRepository(db);

        var found = (await reader.FindAsync(session.RecordingId, ct)).ShouldNotBeNull();
        found.ShouldBe(new StoredSession
        {
            RecordingId = session.RecordingId,
            StartedAtUtc = session.StartedAtUtc,
            DriverName = session.PlayerName,
            PlayerName = session.PlayerName,
            TrackName = session.TrackName,
            LayoutName = session.LayoutName,
            LayoutId = found.LayoutId.ShouldNotBeNull(),
            LayoutLengthMeters = 3934.5,
            CarName = session.CarName,
            SessionType = session.SessionType,
            // JsonElement compares by identity, so its content is checked below.
            Details = found.Details,
            LapCount = 1,
            BestLapTime = lap.LapTime,
            SampleCount = 0,
        });
        RaceRoomDetails.FromJson<RaceRoomSessionDetails>(found.Details)
            .ShouldBe(new RaceRoomSessionDetails { FuelUsageRate = 1, TyreWearRate = 4 });
        var storedLap = (await reader.ListLapsAsync(session.RecordingId, ct)).ShouldHaveSingleItem();
        storedLap.ShouldBe(lap with { Details = storedLap.Details });
        RaceRoomDetails.FromJson<RaceRoomLapDetails>(storedLap.Details).ShouldBe(new RaceRoomLapDetails(2.5f));
    }

    [Fact]
    public async Task The_best_lap_is_the_fastest_valid_one()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        await CreateAsync(session, ct);
        await using var db = fixture.CreateContext();
        var reader = new SessionReadRepository(db);

        await AddLapAsync(1, seconds: 90, isValid: false);
        await AddLapAsync(2, seconds: null, isValid: true);
        (await reader.FindAsync(session.RecordingId, ct)).ShouldNotBeNull().BestLapTime.ShouldBeNull();

        await AddLapAsync(3, seconds: 93, isValid: true);
        await AddLapAsync(4, seconds: 92, isValid: true);
        (await reader.FindAsync(session.RecordingId, ct)).ShouldNotBeNull().BestLapTime.ShouldBe(TimeSpan.FromSeconds(92));

        async Task AddLapAsync(int number, double? seconds, bool isValid) =>
            (await new LapWriter(db).UpsertAsync(
                new LapInfo
                {
                    RecordingId = session.RecordingId,
                    LapNumber = number,
                    LapTime = seconds is { } value ? TimeSpan.FromSeconds(value) : null,
                    IsValid = isValid,
                },
                ct)).Value.ShouldBeOfType<LapRecorded>();
    }

    [Fact]
    public async Task Sessions_on_the_same_layout_share_its_id_and_an_unknown_length_is_absent()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var first = NewSession() with { LayoutLengthMeters = -1 };
        var second = NewSession() with { TrackName = first.TrackName, LayoutLengthMeters = -1 };
        await CreateAsync(first, ct);
        await CreateAsync(second, ct);

        await using var db = fixture.CreateContext();
        var reader = new SessionReadRepository(db);
        var stored = (await reader.FindAsync(first.RecordingId, ct)).ShouldNotBeNull();

        stored.LayoutLengthMeters.ShouldBeNull();
        (await reader.FindAsync(second.RecordingId, ct)).ShouldNotBeNull().LayoutId.ShouldBe(stored.LayoutId.ShouldNotBeNull());
    }

    [Fact]
    public async Task Someone_elses_session_id_is_refused_and_their_session_is_unchanged()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        var other = new SessionUploader(Guid.CreateVersion7(), DriverMismatch: false);
        await CreateAsync(session, ct);

        (await CreateAsync(session, ct, other)).ShouldBeOfType<SessionOfAnotherUploader>();

        await using var db = fixture.CreateContext();
        (await new RaceRoomSessionWriter(db).FindUploaderAsync(session.RecordingId, ct)).ShouldBe(Uploader.PersonId);
        (await new RaceRoomSessionWriter(db).FindUploaderAsync(Guid.CreateVersion7(), ct)).ShouldBeNull();
    }

    /// <summary>Two people cannot both get a session by sending the same id at the same moment.</summary>
    [Fact]
    public async Task Concurrent_creates_by_different_people_give_the_session_to_one_of_them()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => CreateAsync(session, ct, new SessionUploader(Guid.CreateVersion7(), DriverMismatch: false))));

        results.Count(result => result is SessionCreated).ShouldBe(1);
        results.Count(result => result is SessionOfAnotherUploader).ShouldBe(7);
    }

    [Fact]
    public async Task A_session_driven_with_another_account_is_stored_and_marked()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        (await CreateAsync(session, ct, Uploader with { DriverMismatch = true })).ShouldBeOfType<SessionCreated>();

        await using var db = fixture.CreateContext();
        (await new SessionReadRepository(db).FindAsync(session.RecordingId, ct)).ShouldNotBeNull().DriverMismatch.ShouldBeTrue();
    }

    private static readonly SessionUploader Uploader = new(Guid.CreateVersion7(), DriverMismatch: false);

    private async Task<object?> CreateAsync(SessionInfo session, CancellationToken ct, SessionUploader? uploader = null)
    {
        await using var db = fixture.CreateContext();
        return (await new RaceRoomSessionWriter(db).CreateAsync(session, schemaVersion: 1, uploader ?? Uploader, ct)).Value;
    }

    private static SessionInfo NewSession() => new()
    {
        RecordingId = Guid.CreateVersion7(),
        GameVersion = SampleFactory.UniqueGameVersion(),
        Capabilities = SimCapabilities.TyreWear,
        TrackName = SampleFactory.Unique("track"),
        LayoutName = "Grand Prix",
        LayoutLengthMeters = 3934.5f,
        SessionType = SessionType.Race,
        // Whole seconds, because Postgres keeps microseconds and .NET keeps more.
        StartedAtUtc = new DateTimeOffset(2026, 8, 20, 18, 0, 0, TimeSpan.Zero),
        PlayerName = SampleFactory.Unique("driver"),
        SimDriverId = SampleFactory.Unique("sim-driver"),
        CarName = "Test Car",
        SimCarId = SampleFactory.Unique("sim-car"),
        Details = RaceRoomDetails.ToJson(new RaceRoomSessionDetails { FuelUsageRate = 1, TyreWearRate = 4 }),
    };
}
