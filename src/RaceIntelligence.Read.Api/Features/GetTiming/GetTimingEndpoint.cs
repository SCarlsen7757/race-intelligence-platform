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

        var time = new SessionTime();
        var cars = new Dictionary<int, CarLaps>();
        await foreach (var moment in timing.ReadMomentsAsync(id).WithCancellation(ct).ConfigureAwait(false))
        {
            time.MoveTo(moment.CapturedAtUtc, moment.SimulationTime);
            if (!cars.TryGetValue(moment.Car.EntryNumber, out var car))
            {
                cars[moment.Car.EntryNumber] = car = new CarLaps();
            }

            car.Add(time.Seconds, moment.Car);
        }

        // Read last: read first, they could lack a driver who joined just before the rest was read.
        var entries = await timing.ListEntriesAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(entries
            .Where(entry => cars.ContainsKey(entry.EntryNumber))
            .Select(entry => cars[entry.EntryNumber].ToResponse(entry))
            .ToList());
    }
}
