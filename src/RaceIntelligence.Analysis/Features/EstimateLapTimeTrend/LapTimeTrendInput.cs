using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Analysis.Features.EstimateLapTimeTrend;

/// <summary>
/// The completed laps of a single stint, in lap order.
/// </summary>
/// <remarks>
/// Not validated: the caller is responsible for supplying laps that belong to one session and one
/// stint. Laps with duplicate lap numbers are accepted and regressed as-is — repeated x values are
/// legitimate OLS input, and the model already handles the case where they leave no lap-number
/// variance at all.
/// </remarks>
/// <param name="Laps">Completed laps in the stint, in lap order.</param>
public sealed record LapTimeTrendInput(IReadOnlyList<LapInfo> Laps);
