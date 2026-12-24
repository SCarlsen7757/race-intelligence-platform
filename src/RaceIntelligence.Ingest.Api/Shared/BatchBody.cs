using MessagePack;
using Microsoft.AspNetCore.Http.Features;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Ingest.Api.Shared;

internal static class BatchBody
{
    /// <summary>
    /// Largest batch body accepted, in bytes. An ordinary one is three orders of magnitude smaller;
    /// the cap exists so a single request cannot make the server buffer and decode an arbitrarily
    /// large payload.
    /// </summary>
    private const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>Reads a MessagePack body, or says why it cannot be used.</summary>
    internal static async Task<(T? Batch, IResult? Problem)> ReadAsync<T>(HttpContext context, CancellationToken ct)
        where T : class
    {
        if (context.Request.ContentLength > MaxBytes)
        {
            return (null, TooLarge());
        }

        // A body sent without a Content-Length (chunked) gets no free pass: lowering the server's
        // own limit makes the read itself stop at the cap rather than trusting the declared length.
        var sizeLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeLimit is { IsReadOnly: false })
        {
            sizeLimit.MaxRequestBodySize = MaxBytes;
        }

        try
        {
            var batch = await MessagePackSerializer.DeserializeAsync<T>(
                context.Request.Body, TelemetryMessagePackOptions.Default, ct).ConfigureAwait(false);
            return (batch, batch is null ? Missing("batch") : null);
        }
        catch (MessagePackSerializationException ex)
        {
            return (null, Results.Problem(
                statusCode: StatusCodes.Status400BadRequest, title: "Malformed batch", detail: ex.Message));
        }
        catch (BadHttpRequestException)
        {
            return (null, TooLarge());
        }
    }

    internal static IResult SessionIdMismatch(Guid route, Guid batch) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Session id mismatch",
        detail: $"Route session id '{route}' does not match batch session id '{batch}'.");

    internal static IResult Missing(string member) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Incomplete batch",
        detail: $"The batch is missing required member '{member}'.");

    private static IResult TooLarge() => Results.Problem(
        statusCode: StatusCodes.Status413PayloadTooLarge,
        title: "Batch too large",
        detail: $"A batch body may be at most {MaxBytes} bytes.");
}
