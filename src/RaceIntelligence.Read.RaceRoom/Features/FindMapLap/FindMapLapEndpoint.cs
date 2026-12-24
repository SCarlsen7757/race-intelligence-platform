using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.RaceRoom.Features.FindMapLap;

/// <summary>The lap to draw a circuit from.</summary>
/// <param name="Lap">Null when no lap on the circuit has positions.</param>
internal sealed record MapLapResponse(DrivenLap? Lap);

internal static class FindMapLapEndpoint
{
    internal static void MapFindMapLap(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/recordings/{id:guid}/map-lap", FindMapLapAsync);

    /// <summary>Which lap shows where the session's circuit goes. Its positions are read like those of any other lap.</summary>
    private static async Task<IResult> FindMapLapAsync(
        Guid id,
        IRecordingReader recordings,
        ICircuitReader circuits,
        CancellationToken ct) =>
        await recordings.ExistsAsync(id, ct).ConfigureAwait(false)
            ? Results.Ok(new MapLapResponse(await circuits
                .FindLapWithPositionsAsync(id, TelemetryLimits.MaxSamplesPerLap, ct)
                .ConfigureAwait(false)))
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Recording not found",
                detail: $"No recording with id '{id}'.");
}
