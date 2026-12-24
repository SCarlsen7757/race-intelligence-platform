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
        if (await sessions.FindIdAsync(id, ct).ConfigureAwait(false) is not { } sessionId)
        {
            return ProblemResults.SessionNotFound(id);
        }

        var cars = await timing.ListCarsAsync(sessionId, ct).ConfigureAwait(false);
        // Only somebody who is alone can pause the game. The clocks of several games can't be compared.
        var start = cars.Sum(car => car.RecordingIds.Count) > 1
            ? (await timing.ReadAsync(sessionId, after: null, limit: 1, ct).ConfigureAwait(false)).FirstOrDefault()?.CapturedAtUtc
            : null;
        return Results.Ok(cars
            .Where(car => !car.Entry.StartedAgain || car.RecordingIds.Count > 0)
            .Select(car => CarTiming.From(car, start))
            .ToList());
    }
}
