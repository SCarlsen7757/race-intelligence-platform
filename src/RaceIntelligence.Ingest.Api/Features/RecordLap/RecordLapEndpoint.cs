using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Mapping;

namespace RaceIntelligence.Ingest.Api.Features.RecordLap;

internal static class RecordLapEndpoint
{
    internal static void MapRecordLap(this RouteGroupBuilder group) =>
        group.MapPost("/laps", RecordLapAsync);

    /// <summary>Upserts a lap summary by <c>(recording id, LapNumber)</c>. 404 if the recording is unknown.</summary>
    private static async Task<IResult> RecordLapAsync(
        Guid id,
        LapCompletedRequest request,
        ILapWriter writer,
        CancellationToken ct)
    {
        if (!SchemaVersion.IsSupported(request.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(request.SchemaVersion);
        }

        var lap = RecordingContractMapper.ToLapInfo(id, request);
        var result = await writer.UpsertAsync(lap, ct).ConfigureAwait(false);
        return result switch
        {
            LapRecorded => Results.Ok(new { RecordingId = id, request.LapNumber }),
            LapRecordingMissing => ProblemResults.RecordingNotFound(id),
            InvalidDetails invalid => ProblemResults.InvalidDetails(invalid.Message),
        };
    }
}
