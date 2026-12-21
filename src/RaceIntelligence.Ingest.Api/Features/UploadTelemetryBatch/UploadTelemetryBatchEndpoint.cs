using MessagePack;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using RaceIntelligence.Persistence.Core;
using RaceIntelligence.Persistence.Core.Bulk;

namespace RaceIntelligence.Ingest.Api.Features.UploadTelemetryBatch;

internal static class UploadTelemetryBatchEndpoint
{
    internal static void MapUploadTelemetryBatch(this RouteGroupBuilder group) =>
        group.MapPost("/{id:guid}/telemetry:batch", HandleBatchAsync);

    /// <summary>
    /// Largest telemetry batch body accepted, in bytes. A 60 Hz session uploading every few seconds
    /// produces batches three orders of magnitude smaller than this; the cap exists so a single
    /// unauthenticated-at-the-network-edge POST cannot make the server buffer and decode an
    /// arbitrarily large payload.
    /// </summary>
    private const long MaxBatchBodyBytes = 8 * 1024 * 1024;

    private static async Task<IResult> HandleBatchAsync(
        Guid id,
        HttpContext context,
        TelemetryDbContext db,
        ITelemetryWriter writer,
        CancellationToken ct)
    {
        if (context.Request.ContentLength > MaxBatchBodyBytes)
        {
            return PayloadTooLarge();
        }

        // A body sent without a Content-Length (chunked) gets no free pass: lowering the server's
        // own limit makes the read itself stop at the cap rather than trusting the declared length.
        var sizeLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeLimit is { IsReadOnly: false })
        {
            sizeLimit.MaxRequestBodySize = MaxBatchBodyBytes;
        }

        TelemetryBatchRequest? batch;
        try
        {
            batch = await MessagePackSerializer.DeserializeAsync<TelemetryBatchRequest>(
                context.Request.Body, TelemetryMessagePackOptions.Default, ct).ConfigureAwait(false);
        }
        catch (MessagePackSerializationException ex)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Malformed telemetry batch", detail: ex.Message);
        }
        catch (BadHttpRequestException)
        {
            return PayloadTooLarge();
        }

        if (batch is null)
        {
            return MissingMember("batch", sampleIndex: null);
        }

        if (!SchemaVersion.IsSupported(batch.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(batch.SchemaVersion);
        }

        if (batch.SessionId != id)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Session id mismatch",
                detail: $"Route session id '{id}' does not match batch session id '{batch.SessionId}'.");
        }

        var sessionExists = await db.Sessions.AnyAsync(s => s.Id == id, ct).ConfigureAwait(false);
        if (!sessionExists)
        {
            return ProblemResults.SessionNotFound(id);
        }

        if (batch.Samples is null)
        {
            return MissingMember("Samples", sampleIndex: null);
        }

        for (var i = 0; i < batch.Samples.Count; i++)
        {
            if (batch.Samples[i] is null)
            {
                return MissingMember("the sample itself", i);
            }
        }

        if (batch.OperatingWindows is null)
        {
            return MissingMember("OperatingWindows", sampleIndex: null);
        }

        foreach (var window in batch.OperatingWindows)
        {
            if (window is null || !Enum.IsDefined(window.Corner))
            {
                return Results.BadRequest("Each operating window must specify a valid corner.");
            }
        }

        var samples = batch.Samples;

        TelemetryWriteResult result;
        try
        {
            result = await writer.WriteAsync(id, samples, batch.OperatingWindows, ct).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            // A sample in the batch carried a SessionId other than the route/batch session — the
            // writer's own consistency check; surface it as a client error, not a 500.
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid telemetry batch", detail: ex.Message);
        }

        return Results.Ok(new TelemetryBatchResponse(result.Inserted, result.Duplicates, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    private static IResult MissingMember(string member, int? sampleIndex) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Incomplete telemetry batch",
        detail: sampleIndex is { } index
            ? $"Sample at index {index} is missing required member '{member}'."
            : $"The batch is missing required member '{member}'.");

    private static IResult PayloadTooLarge() => Results.Problem(
        statusCode: StatusCodes.Status413PayloadTooLarge,
        title: "Telemetry batch too large",
        detail: $"A telemetry batch body may be at most {MaxBatchBodyBytes} bytes.");
}
