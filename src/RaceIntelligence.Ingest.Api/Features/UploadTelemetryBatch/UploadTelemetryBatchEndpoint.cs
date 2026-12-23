using MessagePack;
using Microsoft.AspNetCore.Http.Features;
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
        group.MapPost("/{id:guid}/telemetry:batch", HandleBatchAsync<TSample>);

    /// <summary>
    /// Largest telemetry batch body accepted, in bytes. A 60 Hz session uploading every few seconds
    /// produces batches three orders of magnitude smaller than this; the cap exists so a single
    /// unauthenticated-at-the-network-edge POST cannot make the server buffer and decode an
    /// arbitrarily large payload.
    /// </summary>
    private const long MaxBatchBodyBytes = 8 * 1024 * 1024;

    private static async Task<IResult> HandleBatchAsync<TSample>(
        Guid id,
        HttpContext context,
        ISessionReader sessions,
        ITelemetryWriter<TSample> writer,
        CancellationToken ct)
        where TSample : class, ITelemetrySample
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

        TelemetryBatchRequest<TSample>? batch;
        try
        {
            batch = await MessagePackSerializer.DeserializeAsync<TelemetryBatchRequest<TSample>>(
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

        if (!await sessions.ExistsAsync(id, ct).ConfigureAwait(false))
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
