using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;

namespace RaceIntelligence.Ingest.Api.Features.UpdateRecording;

internal static class UpdateRecordingEndpoint
{
    internal static void MapUpdateRecording(this RouteGroupBuilder group) =>
        group.MapPatch("/", UpdateRecordingAsync);

    /// <summary>Applies partial updates (end time) to an existing recording. 404 if unknown.</summary>
    private static async Task<IResult> UpdateRecordingAsync(
        Guid id,
        RecordingUpdateRequest request,
        IRecordingWriter recordings,
        CancellationToken ct)
    {
        if (!SchemaVersion.IsSupported(request.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(request.SchemaVersion);
        }

        return await recordings.UpdateAsync(id, new RecordingUpdate(request.EndedAtUtc), ct).ConfigureAwait(false)
            ? Results.Ok(new { Id = id })
            : ProblemResults.RecordingNotFound(id);
    }
}
