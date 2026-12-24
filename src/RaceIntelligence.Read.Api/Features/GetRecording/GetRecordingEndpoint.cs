using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetRecording;

internal static class GetRecordingEndpoint
{
    internal static void MapGetRecording(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}", GetRecordingAsync);

    private static async Task<IResult> GetRecordingAsync(
        Guid id,
        IRecordingReader recordings,
        CancellationToken ct)
    {
        var row = await recordings.FindAsync(id, ct).ConfigureAwait(false);
        return row is null ? ProblemResults.RecordingNotFound(id) : Results.Ok(row.ToResponse());
    }
}
