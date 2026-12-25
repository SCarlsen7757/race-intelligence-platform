using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

/// <param name="RecordingId">The recording read.</param>
/// <param name="Laps">One entry per requested lap, ascending by <see cref="LapSamples.LapNumber"/>.</param>
public sealed record TelemetryResponse(Guid RecordingId, IReadOnlyList<LapSamples> Laps);
