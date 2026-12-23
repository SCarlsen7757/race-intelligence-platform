using System.Text.Json;
using MessagePack;
using RaceIntelligence.Collector.RaceRoom.Tests.Support;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Collector.RaceRoom.Tests;

/// <summary>
/// The names here are the ones the RaceRoom frontend reads. Nothing else checks them: the hub passes
/// the payload on unread, so a rename would only show up as an empty panel.
/// </summary>
public sealed class RaceRoomLiveProjectionTests
{
    private static readonly RaceRoomTelemetrySample Sample = TelemetrySampleFactory.Create(Guid.Empty) with
    {
        BrakePressureFl = 3.1f,
        BrakePressureFr = 3.2f,
        BrakePressureRl = 1.4f,
        BrakePressureRr = null,
        AbsSetting = 3,
        AbsActive = true,
        TractionControlSetting = 4,
        TractionControlActive = false,
        BrakeBias = 0.43f,
        TyreWearRr = null,
        TyreTempFlInner = 84f,
        TyreTempFlMiddle = 85f,
        TyreTempFlOuter = 86f,
        TyreTempRrMiddle = 83f,
        DamageEngine = 0.5f,
        DamageTransmission = null,
    };

    private static JsonElement Project(LiveRate rate, RaceRoomTelemetrySample? sample = null) =>
        Project(new RaceRoomLiveProjection(), new RaceRoomReading(sample ?? Sample, OperatingWindowFactory.Create()), rate);

    private static JsonElement Project(RaceRoomLiveProjection projection, RaceRoomReading reading, LiveRate rate) =>
        JsonElement.Parse(projection.Project(reading, rate).ShouldNotBeNull());

    private static IEnumerable<string> Names(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name);

    [Fact]
    public void The_fast_payload_carries_what_the_driver_is_doing()
    {
        var payload = Project(LiveRate.Fast);

        Names(payload).ShouldBe(
            [
                "simulationTime", "lapNumber", "sector", "trackPositionFraction", "speedMetersPerSecond",
                "throttle", "brake", "clutch", "steering", "gear", "engineRpm", "fuelLeftLiters",
                "brakePressureKiloNewtons", "absSetting", "absActive", "tractionControlSetting",
                "tractionControlActive", "brakeBias",
            ],
            ignoreOrder: true);

        payload.GetProperty("speedMetersPerSecond").GetSingle().ShouldBe(45f);
        payload.GetProperty("absActive").GetBoolean().ShouldBeTrue();

        // FL, FR, RL, RR, which the frontend indexes by position. An unreported corner keeps its
        // place as a null: at zero it would read as a brake that did nothing.
        payload.GetProperty("brakePressureKiloNewtons").EnumerateArray()
            .Select(corner => corner.ValueKind is JsonValueKind.Null ? (float?)null : corner.GetSingle())
            .ShouldBe([3.1f, 3.2f, 1.4f, null]);
    }

    /// <summary>A car with an automatic clutch reports none, which is not a pedal sitting fully up.</summary>
    [Fact]
    public void An_unreported_pedal_is_left_out_rather_than_sent_as_zero() =>
        Names(Project(LiveRate.Fast, Sample with { Clutch = null })).ShouldNotContain("clutch");

    [Fact]
    public void The_medium_payload_carries_the_tyres()
    {
        var payload = Project(LiveRate.Medium);

        Names(payload).ShouldBe(["tyrePressureKpa", "tyreWear", "tyreTemperatureCelsius"], ignoreOrder: true);
        payload.GetProperty("tyrePressureKpa").GetArrayLength().ShouldBe(4);
        payload.GetProperty("tyreWear")[3].ValueKind.ShouldBe(JsonValueKind.Null);

        var temperatures = payload.GetProperty("tyreTemperatureCelsius");
        temperatures[0].GetProperty("inner").GetSingle().ShouldBe(84f);
        temperatures[0].GetProperty("middle").GetSingle().ShouldBe(85f);
        temperatures[0].GetProperty("outer").GetSingle().ShouldBe(86f);
        Names(temperatures[3]).ShouldBe(["middle"]);
    }

    [Fact]
    public void The_slow_payload_carries_the_whole_sample_and_its_windows()
    {
        var payload = Project(LiveRate.Slow);

        Names(payload).ShouldBe(["sample", "operatingWindows"], ignoreOrder: true);
        payload.GetProperty("sample").GetProperty("damageEngine").GetSingle().ShouldBe(0.5f);
        Names(payload.GetProperty("sample")).ShouldNotContain("damageTransmission");

        var windows = payload.GetProperty("operatingWindows");
        windows.GetArrayLength().ShouldBe(4);
        Names(windows[0]).ShouldBe(
            [
                "corner", "compound", "tyreOptimalCelsius", "tyreColdCelsius", "tyreHotCelsius",
                "brakeOptimalCelsius", "brakeColdCelsius", "brakeHotCelsius",
            ],
            ignoreOrder: true);

        // A hot limit of zero would put every tyre permanently over it.
        Names(windows[3]).ShouldNotContain("tyreHotCelsius");
    }

    /// <summary>
    /// Most readings carry no windows, and the one that does is usually not the one a slow frame is
    /// made from.
    /// </summary>
    [Fact]
    public void Windows_are_remembered_until_the_session_changes()
    {
        var projection = new RaceRoomLiveProjection();
        var without = new RaceRoomReading(Sample);

        projection.Project(new RaceRoomReading(Sample, OperatingWindowFactory.Create()), LiveRate.Fast);
        Project(projection, without, LiveRate.Slow).GetProperty("operatingWindows").GetArrayLength().ShouldBe(4);

        projection.Reset();
        Project(projection, without, LiveRate.Slow).GetProperty("operatingWindows").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void What_is_left_of_a_timed_session_is_in_the_slow_frame()
    {
        var timed = new RaceRoomReading(Sample) { Clock = new SessionClock(754.5f, ExtraLap: true) };

        var clock = Project(new RaceRoomLiveProjection(), timed, LiveRate.Slow).GetProperty("clock");

        clock.GetProperty("secondsRemaining").GetSingle().ShouldBe(754.5f);
        clock.GetProperty("extraLap").GetBoolean().ShouldBeTrue();
        Names(Project(new RaceRoomLiveProjection(), new RaceRoomReading(Sample), LiveRate.Slow)).ShouldNotContain("clock");
    }

    /// <summary>
    /// Sent sixty times a second, so every field added here is paid for sixty times over by the
    /// driver's upload. The limit works out at about a quarter of a megabit a second.
    /// </summary>
    [Fact]
    public void The_fast_frame_stays_small()
    {
        // Digits a real reading would have, unlike the round numbers above.
        var busy = Sample with
        {
            SimulationTime = 1234.5678901234,
            LapNumber = 23,
            TrackPositionFraction = 0.41827363f,
            Speed = 58.527363f,
            Throttle = 0.73826178f,
            Brake = 0.12837465f,
            Clutch = 0.51827364f,
            Steering = -0.28374651f,
            EngineRpm = 7218.3647f,
            FuelLeft = 42.518273f,
            BrakePressureFl = 3.1827364f,
            BrakePressureFr = 3.2918273f,
            BrakePressureRl = 1.4182736f,
            BrakePressureRr = 1.5827364f,
            BrakeBias = 0.43827361f,
        };

        byte[] bytes = MessagePackSerializer.Serialize<LivePublisherMessage>(
            new LiveCarFrame(
                Guid.NewGuid(),
                "4242",
                DateTimeOffset.UtcNow,
                LiveRate.Fast,
                new RaceRoomLiveProjection().Project(new RaceRoomReading(busy), LiveRate.Fast).ShouldNotBeNull()),
            LiveMessagePackOptions.Default);

        bytes.Length.ShouldBeLessThan(550, $"actual: {bytes.Length} bytes");
    }
}
