using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Read.Api.Contracts;
using RaceIntelligence.Read.Api.Mapping;

namespace RaceIntelligence.Read.Api.Endpoints;

internal abstract record TelemetryReadResult
{
    internal sealed record Missing(int[] Laps) : TelemetryReadResult;
    internal sealed record Oversized(int Lap, int Count) : TelemetryReadResult;
    internal sealed record Success(TelemetryResponse Response) : TelemetryReadResult;
}

internal sealed class TelemetryReadService(TelemetryReadRepository telemetry)
{
    internal async Task<TelemetryReadResult> ReadAsync(
        Guid id,
        IReadOnlyList<int> laps,
        IReadOnlyList<RaceRoomChannels.Channel> channels,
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
            if (counts[number] > TelemetryReadEndpoints.MaxSamplesPerLap)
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
