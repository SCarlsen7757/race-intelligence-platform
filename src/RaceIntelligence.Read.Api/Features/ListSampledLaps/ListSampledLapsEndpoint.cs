using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.ListSampledLaps;

internal static class ListSampledLapsEndpoint
{
    internal static void MapListSampledLaps(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/telemetry/laps", GetSampledLapsAsync);

    private static async Task<IResult> GetSampledLapsAsync(
        Guid id,
        IRecordingReader recordings,
        ITelemetryReader telemetry,
        CancellationToken ct)
    {
        if (!await recordings.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.RecordingNotFound(id);
        }

        // Which laps can actually be charted, which is not the same list as the session's laps —
        // see ITelemetryReader.ListSampledLapNumbersAsync for why they diverge.
        var laps = await telemetry.ListSampledLapNumbersAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(laps);
    }
}
