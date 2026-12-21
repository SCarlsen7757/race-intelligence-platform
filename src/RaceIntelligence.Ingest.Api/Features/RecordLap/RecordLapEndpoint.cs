using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Mapping;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Ingest.Api.Features.RecordLap;

internal static class RecordLapEndpoint
{
    internal static void MapRecordLap(this RouteGroupBuilder group) =>
        group.MapPost("/{id:guid}/laps", RecordLapAsync);

    /// <summary>Upserts a lap summary by <c>(session id, LapNumber)</c>. 404 if the session is unknown.</summary>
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

        var lap = SessionContractMapper.ToLapInfo(id, request);
        return await writer.UpsertAsync(lap, ct).ConfigureAwait(false)
            ? Results.Ok(new { SessionId = id, request.LapNumber })
            : ProblemResults.SessionNotFound(id);
    }
}
