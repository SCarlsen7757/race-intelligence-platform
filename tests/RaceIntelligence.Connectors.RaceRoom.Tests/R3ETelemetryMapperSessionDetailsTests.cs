using System.Text.Json;
using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>Covers the JSON a session's details become, which is stored permanently.</summary>
public class R3ETelemetryMapperSessionDetailsTests
{
    private static JsonElement SessionDetails(Action<R3ESharedRawBuilder>? configure = null)
    {
        var builder = new R3ESharedRawBuilder().InRaceSession("Details Track", "Details Layout");
        configure?.Invoke(builder);
        var raw = builder.Build();

        var gameVersion = new GameVersionIdentity
        {
            Game = RaceRoomGame.Identity,
            ApiVersionMajor = 3,
            ApiVersionMinor = 5,
            ConnectorVersion = "test",
        };

        return R3ETelemetryMapper.ToSessionInfo(in raw, Guid.NewGuid(), "4242", gameVersion, SimCapabilities.None, DateTimeOffset.UtcNow).Details.ShouldNotBeNull();
    }

    [Fact]
    public void Details_CarryTheSessionSettingsAndVehicleIds()
    {
        var details = SessionDetails(builder => builder.Configure((ref R3ESharedRaw raw) =>
        {
            raw.VehicleInfo.ClassId = 1601;
            raw.VehicleInfo.ModelId = 2922;
            raw.VehicleInfo.ManufacturerId = 3301;
            raw.NumberOfLaps = 12;
        }));

        details.ValueKind.ShouldBe(JsonValueKind.Object);
        details.GetProperty("numberOfLaps").GetInt32().ShouldBe(12);
        details.GetProperty("vehicle").GetProperty("classId").GetInt32().ShouldBe(1601);
        details.GetProperty("vehicle").GetProperty("modelId").GetInt32().ShouldBe(2922);
        details.GetProperty("vehicle").GetProperty("manufacturerId").GetInt32().ShouldBe(3301);
    }

    /// <summary>JSON cannot hold NaN. One bad reading must not stop the poll loop from starting a session.</summary>
    [Fact]
    public void ANotANumberReading_IsLeftOut()
    {
        var details = SessionDetails(builder => builder.Configure((ref R3ESharedRaw raw) => raw.SessionTimeDuration = float.NaN));

        details.TryGetProperty("sessionTimeDurationSeconds", out _).ShouldBeFalse();
    }
}
