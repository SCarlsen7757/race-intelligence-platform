using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

internal closed record TelemetryReadResult
{
    internal sealed record Missing(int[] Laps) : TelemetryReadResult;
    internal sealed record Oversized(int Lap, int Count) : TelemetryReadResult;
    internal sealed record Success(TelemetryResponse Response) : TelemetryReadResult;
}

internal sealed class TelemetryReadService(ITelemetryReader telemetry)
{
    internal async Task<TelemetryReadResult> ReadAsync(
        Guid id,
        IReadOnlyList<int> laps,
        IReadOnlyList<string> channels,
        CancellationToken ct)
    {
        await using var snapshot = await telemetry.BeginReadAsync(ct).ConfigureAwait(false);
        var counts = await telemetry.CountForLapsAsync(id, laps, ct).ConfigureAwait(false);
        var missing = laps.Where(number => !counts.ContainsKey(number)).ToArray();
        if (missing.Length > 0)
        {
            return new TelemetryReadResult.Missing(missing);
        }

        foreach (var number in laps)
        {
            if (counts[number] > TelemetryLimits.MaxSamplesPerLap)
            {
                return new TelemetryReadResult.Oversized(number, counts[number]);
            }
        }

        var rows = await telemetry.ListForLapsAsync(id, laps, channels, ct).ConfigureAwait(false);
        await snapshot.CommitAsync(ct).ConfigureAwait(false);

        var byLap = laps.ToDictionary(number => number, number => new List<TelemetrySampleResponse>(counts[number]));
        foreach (var row in rows)
        {
            byLap[row.Sample.LapNumber].Add(row.Sample.ToResponse(row.Channels));
        }

        var result = laps.Select(number => new LapSamplesResponse(number, byLap[number])).ToArray();
        return new TelemetryReadResult.Success(new TelemetryResponse(id, result));
    }
}
