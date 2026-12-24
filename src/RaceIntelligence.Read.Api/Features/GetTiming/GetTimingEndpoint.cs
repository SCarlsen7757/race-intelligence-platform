using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetTiming;

internal static class GetTimingEndpoint
{
    /// <summary>Five minutes. An hour with 30 cars is 216,000 rows, which is too much for one answer.</summary>
    internal const int MaxSnapshots = 600;

    internal static void MapGetTiming(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/timing", GetTimingAsync);

    private static async Task<IResult> GetTimingAsync(
        Guid id,
        ISessionReader sessions,
        ITimingReader timing,
        CancellationToken ct,
        int from = 0,
        int limit = MaxSnapshots)
    {
        if (limit is < 1 or > MaxSnapshots)
        {
            return ProblemResults.InvalidQuery("limit", $"must be from 1 to {MaxSnapshots}.");
        }

        if (!await sessions.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.SessionNotFound(id);
        }

        var entries = await timing.ListEntriesAsync(id, ct).ConfigureAwait(false);
        var snapshots = await timing.ReadAsync(id, from, limit, ct).ConfigureAwait(false);
        return Results.Ok(new TimingResponse(
            entries, snapshots, snapshots.Count == limit ? snapshots[^1].SnapshotNumber + 1 : null));
    }
}
