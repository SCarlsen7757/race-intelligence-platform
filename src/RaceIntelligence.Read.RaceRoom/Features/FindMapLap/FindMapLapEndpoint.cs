using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Read.Api.Features.GetLapTelemetry;

namespace RaceIntelligence.Read.RaceRoom.Features.FindMapLap;

/// <summary>The lap to draw a circuit from.</summary>
/// <param name="Lap">Null when no lap on the circuit has positions.</param>
internal sealed record MapLapResponse(DrivenLap? Lap);

internal static class FindMapLapEndpoint
{
    internal static void MapFindMapLap(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/sessions/{id:guid}/map-lap", FindMapLapAsync);

    /// <summary>Which lap shows where the session's circuit goes. Its positions are read like those of any other lap.</summary>
    private static async Task<IResult> FindMapLapAsync(
        Guid id,
        ISessionReader sessions,
        ICircuitReader circuits,
        CancellationToken ct) =>
        await sessions.ExistsAsync(id, ct).ConfigureAwait(false)
            ? Results.Ok(new MapLapResponse(await circuits
                .FindLapWithPositionsAsync(id, TelemetryLimits.MaxSamplesPerLap, ct)
                .ConfigureAwait(false)))
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Session not found",
                detail: $"No session with id '{id}'.");
}
