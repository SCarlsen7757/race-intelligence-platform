using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class RecordingWriterTests(PostgresFixture fixture)
{
    [Fact]
    public async Task A_repeated_create_reports_that_the_session_was_already_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        (await CreateAsync(session, ct)).ShouldBeOfType<RecordingCreated>();
        (await CreateAsync(session, ct)).ShouldBeOfType<RecordingAlreadyExists>();
    }

    [Fact]
    public async Task Concurrent_creates_store_one_session_and_none_of_them_fails()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CreateAsync(session, ct)));

        results.Count(result => result is RecordingCreated).ShouldBe(1);
        results.Count(result => result is RecordingAlreadyExists).ShouldBe(7);
        await using var db = fixture.CreateContext();
        (await db.Tracks.CountAsync(t => t.Name == session.TrackName, ct)).ShouldBe(1);
        (await db.Drivers.CountAsync(d => d.SimDriverId == session.SimDriverId, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task A_code_that_does_not_fit_is_refused_and_stores_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession() with { Details = RaceRoomDetails.ToJson(new RaceRoomSessionDetails { TyreWearRate = short.MaxValue + 1 }) };

        (await CreateAsync(session, ct)).ShouldBe(
            new RecordingValueOutOfRange("TyreWearRate", short.MaxValue + 1, short.MinValue, short.MaxValue));

        await using var db = fixture.CreateContext();
        (await db.Tracks.CountAsync(t => t.Name == session.TrackName, ct)).ShouldBe(0);
    }

    [Fact]
    public async Task An_update_changes_only_the_end_time()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        await CreateAsync(session, ct);
        var endedAt = session.StartedAtUtc.AddMinutes(20);

        await using var db = fixture.CreateContext();
        (await new RecordingWriter(db).UpdateAsync(session.RecordingId, new RecordingUpdate(endedAt), ct)).ShouldBeTrue();
        (await new RecordingWriter(db).UpdateAsync(Guid.CreateVersion7(), new RecordingUpdate(endedAt), ct)).ShouldBeFalse();

        await using var check = fixture.CreateContext();
        var stored = await Ef.SingleAsync(check.Recordings, r => r.Id == session.RecordingId, ct);
        stored.EndedAt.ShouldBe(endedAt);
        stored.StartedAt.ShouldBe(session.StartedAtUtc);
    }

    /// <summary>Another value in every field, so that two that are swapped do not look the same.</summary>
    [Fact]
    public async Task The_details_of_a_session_come_back_as_they_were_sent()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.ImportListAsync();
        var vehicle = new RaceRoomVehicleDetails
        {
            CarNumber = 62, ClassId = 1703, ModelId = 12405, SlotId = 11, TeamId = 12475, LiveryId = 12473, ManufacturerId = 10395, EngineType = 12,
        };
        var details = new RaceRoomSessionDetails
        {
            FuelUsageRate = 1,
            TyreWearRate = 2,
            GameMode = 3,
            SessionLengthFormat = 4,
            NumberOfLaps = 5,
            SessionTimeDurationSeconds = 6.5f,
            PitWindowStart = 7,
            PitWindowEnd = 8,
            MaxIncidentPoints = 9,
            ControlType = 10,
            Vehicle = vehicle,
        };
        foreach (var part in (object[])[details, vehicle])
        {
            part.GetType().GetProperties().ShouldAllBe(field => field.GetValue(part) != null);
        }

        var session = NewSession() with { SimCarId = "12405", SimCarClassId = "1703", SimLiveryId = "12473", Details = RaceRoomDetails.ToJson(details) };
        await CreateAsync(session, ct);

        await using var db = fixture.CreateContext();
        RaceRoomDetails.FromJson<RaceRoomSessionDetails>((await SampleFactory.ReadRecordingAsync(db, session.RecordingId)).Details).ShouldBe(details);
    }

    [Fact]
    public async Task What_RaceRoom_does_not_know_is_not_stored_as_if_it_were_a_value()
    {
        var ct = TestContext.Current.CancellationToken;
        var nothing = NewSession() with
        {
            SimCarId = null,
            Details = JsonElement.Parse("""
                {
                    "fuelUsageRate":-1,"tyreWearRate":-1,"gameMode":-1,"sessionLengthFormat":-1,"numberOfLaps":-1,"sessionTimeDurationSeconds":-1,
                    "pitWindowStart":-1,"pitWindowEnd":-1,"maxIncidentPoints":-1,"controlType":-1,"vehicle":{"carNumber":-1,"slotId":-1,"engineType":-1}
                }
                """),
        };
        await CreateAsync(nothing, ct);

        await using var db = fixture.CreateContext();
        (await SampleFactory.ReadRecordingAsync(db, nothing.RecordingId)).Details.ShouldBeNull();
    }

    [Fact]
    public async Task A_number_that_could_not_be_read_again_is_refused()
    {
        var session = NewSession() with { Details = JsonElement.Parse("""{"sessionTimeDurationSeconds":1e100}""") };

        (await CreateAsync(session, TestContext.Current.CancellationToken)).ShouldBeOfType<InvalidDetails>();
    }

    /// <summary>Everybody can read them.</summary>
    [Fact]
    public async Task Something_unknown_in_the_details_is_not_stored_and_no_details_stay_none()
    {
        var ct = TestContext.Current.CancellationToken;
        var some = NewSession() with { SimCarId = null, Details = JsonElement.Parse("""{"vehicle":{"userId":1234567,"slotId":5}}""") };
        var none = NewSession() with { SimCarId = null, Details = null };
        await CreateAsync(some, ct);
        await CreateAsync(none, ct);

        await using var db = fixture.CreateContext();
        (await SampleFactory.ReadRecordingAsync(db, some.RecordingId)).Details.ShouldNotBeNull().GetRawText().ShouldBe("""{"vehicle":{"slotId":5}}""");
        (await SampleFactory.ReadRecordingAsync(db, none.RecordingId)).Details.ShouldBeNull();
    }

    [Fact]
    public async Task A_stored_session_reads_back_with_its_names_and_laps()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession() with { SimCarId = "13169" };
        await fixture.ImportListAsync();
        await CreateAsync(session, ct);
        var lap = new LapInfo { RecordingId = session.RecordingId, LapNumber = 1, LapTime = TimeSpan.FromSeconds(92.5), IsValid = true, Details = RaceRoomDetails.ToJson(new RaceRoomLapDetails(2.5f)) };

        await using var db = fixture.CreateContext();
        (await new LapWriter(db).UpsertAsync(lap, ct)).Value.ShouldBeOfType<LapRecorded>();
        var reader = new RecordingReadRepository(db);

        var stored = (await new SessionReadRepository(db).FindAsync(session.RecordingId, ct)).ShouldNotBeNull();
        (stored.TrackName, stored.LayoutName, stored.LayoutLengthMeters, stored.SessionType)
            .ShouldBe((session.TrackName, session.LayoutName, 3934.5, session.SessionType));
        var found = stored.Recordings.ShouldHaveSingleItem();
        found.ShouldBe(new StoredRecording
        {
            RecordingId = session.RecordingId,
            SessionId = session.RecordingId,
            EntryNumber = 0,
            StartedAtUtc = session.StartedAtUtc,
            DriverId = found.DriverId,
            SimDriverId = session.SimDriverId,
            DriverName = session.PlayerName!,
            CarName = "Porsche 963",
            // JsonElement compares by identity, so its content is checked below.
            Details = found.Details,
            LapCount = 1,
            BestLapTime = lap.LapTime,
            HasTelemetry = false,
        });
        RaceRoomDetails.FromJson<RaceRoomSessionDetails>(found.Details)
            .ShouldBe(new RaceRoomSessionDetails
            {
                FuelUsageRate = 1, TyreWearRate = 4, Vehicle = new() { ModelId = 13169, ClassId = 13129, ManufacturerId = 3013 },
            });
        var storedLap = (await reader.ListLapsAsync(session.RecordingId, ct)).ShouldHaveSingleItem();
        storedLap.ShouldBe(lap with { Details = storedLap.Details });
        RaceRoomDetails.FromJson<RaceRoomLapDetails>(storedLap.Details).ShouldBe(new RaceRoomLapDetails(2.5f));
    }

    [Fact]
    public async Task The_best_lap_is_the_fastest_valid_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        await CreateAsync(session, ct);
        await using var db = fixture.CreateContext();

        await AddLapAsync(1, seconds: 90, isValid: false);
        await AddLapAsync(2, seconds: null, isValid: true);
        (await SampleFactory.ReadRecordingAsync(db, session.RecordingId)).BestLapTime.ShouldBeNull();

        await AddLapAsync(3, seconds: 93, isValid: true);
        await AddLapAsync(4, seconds: 92, isValid: true);
        (await SampleFactory.ReadRecordingAsync(db, session.RecordingId)).BestLapTime.ShouldBe(TimeSpan.FromSeconds(92));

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
        var ct = TestContext.Current.CancellationToken;
        var first = NewSession() with { LayoutLengthMeters = -1 };
        var second = NewSession() with { SimLayoutId = first.SimLayoutId, LayoutLengthMeters = -1 };
        await CreateAsync(first, ct);
        await CreateAsync(second, ct);

        await using var db = fixture.CreateContext();
        var reader = new SessionReadRepository(db);
        var stored = (await reader.FindAsync(first.RecordingId, ct)).ShouldNotBeNull();

        stored.LayoutLengthMeters.ShouldBeNull();
        (await reader.FindAsync(second.RecordingId, ct)).ShouldNotBeNull().LayoutId.ShouldBe(stored.LayoutId.ShouldNotBeNull());
    }

    [Fact]
    public async Task A_session_keeps_its_length_when_the_layout_has_another_one_later()
    {
        var ct = TestContext.Current.CancellationToken;
        var before = NewSession() with { LayoutLengthMeters = null };
        SessionInfo On(float length) => NewSession() with { SimLayoutId = before.SimLayoutId, LayoutLengthMeters = length };
        var (first, updated) = (On(3934.5f), On(4000));
        await CreateAsync(before, ct);
        await CreateAsync(first, ct);
        await CreateAsync(updated, ct);

        await using var db = fixture.CreateContext();
        var reader = new SessionReadRepository(db);
        var stored = new[]
        {
            (await reader.FindAsync(before.RecordingId, ct)).ShouldNotBeNull(),
            (await reader.FindAsync(first.RecordingId, ct)).ShouldNotBeNull(),
            (await reader.FindAsync(updated.RecordingId, ct)).ShouldNotBeNull(),
        };

        stored.Select(session => session.LayoutLengthMeters).ShouldBe([null, 3934.5, 4000]);
        stored.Select(session => session.LayoutId).Distinct().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Someone_elses_recording_id_is_refused_and_their_recording_is_unchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();
        var other = new RecordingUploader(Guid.CreateVersion7(), DriverMismatch: false);
        await CreateAsync(session, ct);

        (await CreateAsync(session, ct, other)).ShouldBeOfType<RecordingOfAnotherUploader>();

        await using var db = fixture.CreateContext();
        (await new RecordingWriter(db).FindUploaderAsync(session.RecordingId, ct)).ShouldBe(Uploader.PersonId);
        (await new RecordingWriter(db).FindUploaderAsync(Guid.CreateVersion7(), ct)).ShouldBeNull();
    }

    /// <summary>Two people cannot both get a session by sending the same id at the same moment.</summary>
    [Fact]
    public async Task Concurrent_creates_by_different_people_give_the_session_to_one_of_them()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => CreateAsync(session, ct, new RecordingUploader(Guid.CreateVersion7(), DriverMismatch: false))));

        results.Count(result => result is RecordingCreated).ShouldBe(1);
        results.Count(result => result is RecordingOfAnotherUploader).ShouldBe(7);
    }

    [Fact]
    public async Task A_session_driven_with_another_account_is_stored_and_marked()
    {
        var ct = TestContext.Current.CancellationToken;
        var session = NewSession();

        (await CreateAsync(session, ct, Uploader with { DriverMismatch = true })).ShouldBeOfType<RecordingCreated>();

        await using var db = fixture.CreateContext();
        (await SampleFactory.ReadRecordingAsync(db, session.RecordingId)).DriverMismatch.ShouldBeTrue();
    }

    private static readonly RecordingUploader Uploader = new(Guid.CreateVersion7(), DriverMismatch: false);

    private async Task<object?> CreateAsync(SessionInfo session, CancellationToken ct, RecordingUploader? uploader = null)
    {
        await using var db = fixture.CreateContext();
        return (await new RecordingWriter(db).CreateAsync(session, schemaVersion: 1, uploader ?? Uploader, ct)).Value;
    }

    private static SessionInfo NewSession() => new()
    {
        RecordingId = Guid.CreateVersion7(),
        GameVersion = SampleFactory.UniqueGameVersion(),
        TrackName = SampleFactory.Unique("track"),
        LayoutName = "Grand Prix",
        LayoutLengthMeters = 3934.5f,
        SessionType = SessionType.Race,
        // Whole seconds, because Postgres keeps microseconds and .NET keeps more.
        StartedAtUtc = new DateTimeOffset(2026, 8, 20, 18, 0, 0, TimeSpan.Zero),
        PlayerName = SampleFactory.Unique("driver"),
        SimDriverId = SampleFactory.Unique("sim-driver"),
        SimTrackId = SampleFactory.UniqueId(),
        SimLayoutId = SampleFactory.UniqueId(),
        SimCarId = SampleFactory.UniqueId(),
        Details = RaceRoomDetails.ToJson(new RaceRoomSessionDetails { FuelUsageRate = 1, TyreWearRate = 4 }),
    };
}
