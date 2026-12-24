using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetTiming;

internal static class GetTimingEndpoint
{
    internal static void MapGetTiming(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/timing", GetTimingAsync);

    /// <summary>Everybody's laps. Empty when the timing was not saved.</summary>
    private static async Task<IResult> GetTimingAsync(
        Guid id,
        ISessionReader sessions,
        ITimingReader timing,
        CancellationToken ct)
    {
        if (!await sessions.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.SessionNotFound(id);
        }

        var start = (await timing.ReadAsync(id, from: 0, limit: 1, ct).ConfigureAwait(false)).FirstOrDefault()?.CapturedAtUtc;
        var cars = await timing.ListCarsAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(cars.Select(car => CarTiming.From(car, start)).ToList());
    }
}
