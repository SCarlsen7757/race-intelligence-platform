using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.RaceRoom.Features.ListPedalsAndGears;

internal static class ListPedalsAndGearsEndpoint
{
    internal static void MapListPedalsAndGears(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/recordings/{id:guid}/pedals-and-gears", ListPedalsAndGearsAsync);

    /// <summary>
    /// What the driver did with the pedals on every lap, and the gears the car was in. The limits come from the page,
    /// because its charts have the same ones.
    /// </summary>
    private static async Task<IResult> ListPedalsAndGearsAsync(
        Guid id,
        double pressed,
        double full,
        HttpContext context,
        IRecordingReader recordings,
        ITelemetryReader telemetry,
        IDrivingReader driving,
        CancellationToken ct) =>
        await recordings.ExistsAsync(id, ct).ConfigureAwait(false)
            ? await StoredSamples
                .AnswerAsync(
                    context,
                    telemetry,
                    id,
                    laps: null,
                    async () => Results.Ok(await driving.ListPedalsAndGearsAsync(id, pressed, full, ct).ConfigureAwait(false)),
                    ct)
                .ConfigureAwait(false)
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Recording not found",
                detail: $"No recording with id '{id}'.");
}
