using RaceIntelligence.Core.Storage;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Ingest.Api.Features.UploadTelemetryBatch;

internal static class UploadTelemetryBatchEndpoint
{
    internal static void MapUploadTelemetryBatch<TSample>(this RouteGroupBuilder group)
        where TSample : class, ITelemetrySample =>
        group.MapPost("/telemetry:batch", HandleBatchAsync<TSample>);

    private static async Task<IResult> HandleBatchAsync<TSample>(
        Guid id,
        HttpContext context,
        ITelemetryWriter<TSample> writer,
        CancellationToken ct)
        where TSample : class, ITelemetrySample
    {
        var (batch, problem) = await BatchBody.ReadAsync<TelemetryBatchRequest<TSample>>(context, ct).ConfigureAwait(false);
        if (batch is null)
        {
            return problem!;
        }

        if (!SchemaVersion.IsSupported(batch.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(batch.SchemaVersion);
        }

        if (batch.RecordingId != id)
        {
            return BatchBody.RecordingIdMismatch(id, batch.RecordingId);
        }

        if (batch.Samples is null)
        {
            return BatchBody.Missing("Samples");
        }

        for (var i = 0; i < batch.Samples.Count; i++)
        {
            if (batch.Samples[i] is null)
            {
                return BatchBody.Missing($"Samples at index {i}");
            }
        }

        TelemetryWriteResult result;
        try
        {
            result = await writer.WriteAsync(id, batch.Samples, ct).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            // The writer refused a value in the batch. That is the sender's error, not a 500.
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid telemetry batch", detail: ex.Message);
        }

        return Results.Ok(new TelemetryBatchResponse(result.Inserted, result.Duplicates, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }
}
