using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

internal static class TelemetryResponseMapper
{
    /// <summary>One telemetry sample, optionally carrying the extra channels asked for.</summary>
    public static TelemetrySampleResponse ToResponse(
        this LapSample sample,
        IReadOnlyDictionary<string, object?>? channels = null) => new(
        sample.SequenceNumber,
        sample.Timestamp,
        sample.SimulationTime,
        sample.LapNumber,
        sample.Sector,
        sample.Speed,
        sample.Throttle,
        sample.Brake,
        sample.Clutch,
        sample.Steering,
        sample.Gear,
        sample.EngineRpm,
        sample.FuelLeft,
        sample.Position,
        sample.TrackPositionFraction,
        channels);
}
