using System.Text.Json;
using RaceIntelligence.Collector.Plugins.Ingest.Mapping;
using RaceIntelligence.Collector.Plugins.Ingest.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests.Mapping;

/// <summary>
/// Covers the Core-to-wire mapping the collector owns. Every assertion here uses a distinct value
/// per field: a positional record constructor makes two adjacent same-typed fields trivially
/// transposable, and a test that reuses the same value for both would pass either way.
/// </summary>
public class CollectorRequestMapperTests
{
    [Fact]
    public void ToSessionCreateRequest_maps_the_three_sim_identifier_strings_to_their_own_fields()
    {
        // SimCarId, SimCarClassId and SimManufacturerId are three consecutive nullable strings at
        // the end of the positional request record -- the single easiest place in this codebase to
        // transpose two arguments without the compiler noticing.
        var session = SessionInfoFactory.Create() with
        {
            SimCarId = "car-2922",
            SimCarClassId = "class-1601",
            SimManufacturerId = "manufacturer-3301",
        };

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.SimCarId.ShouldBe("car-2922");
        request.SimCarClassId.ShouldBe("class-1601");
        request.SimManufacturerId.ShouldBe("manufacturer-3301");
    }

    [Fact]
    public void ToSessionCreateRequest_keeps_an_unknown_sim_identifier_null_rather_than_borrowing_a_neighbour()
    {
        // The realistic partial case: a sim that reports a car id but no manufacturer id. A
        // transposition or an accidental fallback would silently fill the null one in.
        var session = SessionInfoFactory.Create() with
        {
            SimCarId = "car-only",
            SimCarClassId = null,
            SimManufacturerId = null,
        };

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.SimCarId.ShouldBe("car-only");
        request.SimCarClassId.ShouldBeNull();
        request.SimManufacturerId.ShouldBeNull();
    }

    [Fact]
    public void ToSessionCreateRequest_keeps_the_sim_identifiers_distinct_from_the_human_readable_names()
    {
        // Names and ids are both nullable strings on the same record. RaceRoom populates the ids
        // and leaves the names null; a sim with names would do the opposite. Neither may leak into
        // the other's field.
        var session = SessionInfoFactory.Create() with
        {
            CarName = "name-car",
            CarClassName = "name-class",
            ManufacturerName = "name-manufacturer",
            SimCarId = "id-car",
            SimCarClassId = "id-class",
            SimManufacturerId = "id-manufacturer",
        };

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.CarName.ShouldBe("name-car");
        request.CarClassName.ShouldBe("name-class");
        request.ManufacturerName.ShouldBe("name-manufacturer");
        request.SimCarId.ShouldBe("id-car");
        request.SimCarClassId.ShouldBe("id-class");
        request.SimManufacturerId.ShouldBe("id-manufacturer");
    }

    [Fact]
    public void ToSessionCreateRequest_maps_the_identifying_and_track_fields()
    {
        var startedAt = DateTimeOffset.UtcNow.AddMinutes(-30);
        var session = SessionInfoFactory.Create(startedAtUtc: startedAt) with
        {
            TrackName = "Track Name",
            LayoutName = "Layout Name",
            LayoutLengthMeters = 4321f,
            SessionType = (SessionType)2,
            PlayerName = "Player Name",
        };

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.RecordingId.ShouldBe(session.RecordingId);
        request.TrackName.ShouldBe("Track Name");
        request.LayoutName.ShouldBe("Layout Name");
        request.LayoutLengthMeters.ShouldBe(4321f);
        request.SessionType.ShouldBe(2);
        request.StartedAtUtc.ShouldBe(startedAt);
        request.PlayerName.ShouldBe("Player Name");
        request.Capabilities.ShouldBe((ulong)session.Capabilities);
    }

    [Fact]
    public void Details_are_passed_on_unread_and_stay_null_when_there_are_none()
    {
        var details = JsonElement.Parse("""{"gameMode":3}""");
        var session = SessionInfoFactory.Create();
        var lap = new LapInfo { RecordingId = session.RecordingId, LapNumber = 1 };

        CollectorRequestMapper.ToRecordingCreateRequest(session with { Details = details }).Details.ShouldBe(details);
        CollectorRequestMapper.ToRecordingCreateRequest(session with { Details = null }).Details.ShouldBeNull();
        CollectorRequestMapper.ToLapCompletedRequest(lap with { Details = details }).Details.ShouldBe(details);
        CollectorRequestMapper.ToLapCompletedRequest(lap).Details.ShouldBeNull();
    }

    [Fact]
    public void ToLapCompletedRequest_maps_every_lap_field_to_its_own_slot()
    {
        var lap = new LapInfo
        {
            RecordingId = Guid.NewGuid(),
            LapNumber = 5,
            LapTime = TimeSpan.FromSeconds(91),
            IsValid = true,
        };

        var request = CollectorRequestMapper.ToLapCompletedRequest(lap);

        request.LapNumber.ShouldBe(5);
        request.LapTime.ShouldBe(TimeSpan.FromSeconds(91));
        request.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void ToLapCompletedRequest_carries_unknown_lap_values_through_as_null()
    {
        var lap = new LapInfo { RecordingId = Guid.NewGuid(), LapNumber = 2, IsValid = false };

        var request = CollectorRequestMapper.ToLapCompletedRequest(lap);

        request.LapTime.ShouldBeNull();
        request.IsValid.ShouldBeFalse();
    }

    [Fact]
    public void ToSessionEndedRequest_sets_the_end_time()
    {
        var endedAt = DateTimeOffset.UtcNow;

        var request = CollectorRequestMapper.ToRecordingEndedRequest(endedAt);

        request.EndedAtUtc.ShouldBe(endedAt);
    }

    [Fact]
    public void ToSessionCreateRequest_carries_driver_identity()
    {
        var session = SessionInfoFactory.Create();

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.SimDriverId.ShouldBe(session.SimDriverId);
        request.PlayerName.ShouldBe(session.PlayerName);
    }

    [Fact]
    public void ToSessionCreateRequest_leaves_unknown_driver_identity_null()
    {
        var session = SessionInfoFactory.Create() with
        {
            SimDriverId = null,
            PlayerName = null,
        };

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.SimDriverId.ShouldBeNull();
        request.PlayerName.ShouldBeNull();
    }

    [Fact]
    public void ToSessionCreateRequest_does_not_transpose_the_sim_raw_identifiers()
    {
        var session = SessionInfoFactory.Create() with
        {
            SimDriverId = "driver-1",
            SimCarId = "car-2",
            SimCarClassId = "class-3",
            SimManufacturerId = "manufacturer-4",
        };

        var request = CollectorRequestMapper.ToRecordingCreateRequest(session);

        request.SimDriverId.ShouldBe("driver-1");
        request.SimCarId.ShouldBe("car-2");
        request.SimCarClassId.ShouldBe("class-3");
        request.SimManufacturerId.ShouldBe("manufacturer-4");
    }
}
