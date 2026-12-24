using System.Text.Json;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Ingest.Api.Tests.Support;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Mapping;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Mapping;

/// <summary>Pure, no-Docker unit tests for <see cref="RecordingContractMapper"/> and <see cref="GameVersionContractMapper"/>.</summary>
public sealed class RecordingContractMapperTests
{
    [Fact]
    public void ToSessionInfo_maps_every_field_including_raw_capability_and_session_type_ints()
    {
        var request = DtoFactory.RecordingCreateRequest() with
        {
            Capabilities = (ulong)(SimCapabilities.TyreWear | SimCapabilities.TyrePressure),
            SessionType = (int)SessionType.Qualifying,
        };

        var info = RecordingContractMapper.ToSessionInfo(request);

        info.RecordingId.ShouldBe(request.RecordingId);
        info.GameVersion.Game.Key.ShouldBe(request.GameVersion.GameKey);
        info.GameVersion.ConnectorVersion.ShouldBe(request.GameVersion.ConnectorVersion);
        info.Capabilities.ShouldBe(SimCapabilities.TyreWear | SimCapabilities.TyrePressure);
        info.SessionType.ShouldBe(SessionType.Qualifying);
        info.TrackName.ShouldBe(request.TrackName);
        info.LayoutName.ShouldBe(request.LayoutName);
        info.PlayerName.ShouldBe(request.PlayerName);
        info.CarName.ShouldBe(request.CarName);
    }

    [Fact]
    public void Details_are_passed_on_unread_and_stay_null_when_there_are_none()
    {
        var details = JsonElement.Parse("""{"pushToPass":true}""");
        var session = DtoFactory.RecordingCreateRequest();
        var lap = new LapCompletedRequest(SchemaVersion.Current, 1, null, true, details);

        RecordingContractMapper.ToSessionInfo(session with { Details = details }).Details.ShouldBe(details);
        RecordingContractMapper.ToSessionInfo(session with { Details = null }).Details.ShouldBeNull();
        RecordingContractMapper.ToLapInfo(session.RecordingId, lap).Details.ShouldBe(details);
        RecordingContractMapper.ToLapInfo(session.RecordingId, lap with { Details = null }).Details.ShouldBeNull();
    }

    [Theory]
    [InlineData("sim-driver-4711")]
    [InlineData(null)] // a sim that reports no driver id must not gain a fabricated one
    public void ToSessionInfo_carries_the_sim_driver_id(string? simDriverId) =>
        RecordingContractMapper.ToSessionInfo(DtoFactory.RecordingCreateRequest() with { SimDriverId = simDriverId })
            .SimDriverId.ShouldBe(simDriverId);

    [Fact]
    public void ToLapInfo_never_accepts_a_quality_score_from_the_wire()
    {
        var request = new LapCompletedRequest(SchemaVersion.Current, LapNumber: 3, LapTime: TimeSpan.FromMinutes(1.5), IsValid: true, Details: null);
        var recordingId = Guid.CreateVersion7();

        var lap = RecordingContractMapper.ToLapInfo(recordingId, request);

        lap.RecordingId.ShouldBe(recordingId);
        lap.LapNumber.ShouldBe(3);
        lap.LapTime.ShouldBe(TimeSpan.FromMinutes(1.5));
        lap.IsValid.ShouldBeTrue();
        lap.QualityScore.ShouldBeNull("the collector performs no analysis; quality score is computed later");
    }

    [Fact]
    public void GameVersionContractMapper_round_trips_through_core()
    {
        var dto = DtoFactory.UniqueGameVersion();

        var core = GameVersionContractMapper.ToCore(dto);
        var roundTripped = GameVersionContractMapper.ToDto(core);

        roundTripped.ShouldBe(dto);
    }

    [Fact]
    public void GameVersionContractMapper_preserves_a_null_game_version_string()
    {
        var dto = DtoFactory.UniqueGameVersion() with { GameVersion = null };

        var core = GameVersionContractMapper.ToCore(dto);

        core.GameVersion.ShouldBeNull();
    }
}
