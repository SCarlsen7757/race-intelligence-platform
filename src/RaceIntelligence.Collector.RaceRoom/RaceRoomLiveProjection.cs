using System.Text.Json;
using System.Text.Json.Serialization;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Collector.RaceRoom;

/// <summary>Decides which RaceRoom channels are watched live, and at which rate.</summary>
public sealed class RaceRoomLiveProjection : ILiveProjection<RaceRoomReading>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The windows from the last reading that carried any, since most readings do not.</summary>
    private IReadOnlyList<OperatingWindow> _operatingWindows = [];

    /// <inheritdoc />
    public void Reset() => _operatingWindows = [];

    /// <inheritdoc />
    public byte[]? Project(RaceRoomReading sample, LiveRate rate)
    {
        ArgumentNullException.ThrowIfNull(sample);

        _operatingWindows = sample.OperatingWindows ?? _operatingWindows;

        return rate switch
        {
            LiveRate.Fast => JsonSerializer.SerializeToUtf8Bytes(Fast(sample.Sample), Json),
            LiveRate.Medium => JsonSerializer.SerializeToUtf8Bytes(Medium(sample.Sample), Json),
            LiveRate.Slow => JsonSerializer.SerializeToUtf8Bytes(
                new RaceRoomSlowPayload(sample.Sample, _operatingWindows, sample.Clock), Json),
            _ => throw new ArgumentOutOfRangeException(nameof(rate), rate, null),
        };
    }

    private static RaceRoomFastPayload Fast(RaceRoomTelemetrySample sample) => new(
        sample.SimulationTime,
        sample.LapNumber,
        sample.Sector,
        sample.TrackPositionFraction,
        sample.Speed,
        sample.Throttle,
        sample.Brake,
        sample.Clutch,
        sample.Steering,
        sample.Gear,
        sample.EngineRpm,
        sample.FuelLeft,
        [sample.BrakePressureFl, sample.BrakePressureFr, sample.BrakePressureRl, sample.BrakePressureRr],
        sample.AbsSetting,
        sample.AbsActive,
        sample.TractionControlSetting,
        sample.TractionControlActive,
        sample.BrakeBias);

    private static RaceRoomMediumPayload Medium(RaceRoomTelemetrySample sample) => new(
        [sample.TyrePressureFl, sample.TyrePressureFr, sample.TyrePressureRl, sample.TyrePressureRr],
        [sample.TyreWearFl, sample.TyreWearFr, sample.TyreWearRl, sample.TyreWearRr],
        [
            new(sample.TyreTempFlInner, sample.TyreTempFlMiddle, sample.TyreTempFlOuter),
            new(sample.TyreTempFrInner, sample.TyreTempFrMiddle, sample.TyreTempFrOuter),
            new(sample.TyreTempRlInner, sample.TyreTempRlMiddle, sample.TyreTempRlOuter),
            new(sample.TyreTempRrInner, sample.TyreTempRrMiddle, sample.TyreTempRrOuter),
        ]);
}
