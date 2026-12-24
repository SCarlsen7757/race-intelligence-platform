using System.Buffers;
using System.IO.Compression;
using MessagePack;
using Microsoft.AspNetCore.Http.Features;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Ingest.Api.Shared;

internal static class BatchBody
{
    /// <summary>
    /// Largest batch body accepted, in bytes. An ordinary one is three orders of magnitude smaller;
    /// the cap exists so a single request cannot make the server buffer and decode an arbitrarily
    /// large payload. It counts for what is sent, and again for what that unpacks to.
    /// </summary>
    internal const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>Reads a MessagePack body, compressed with Brotli or not, or says why it cannot be used.</summary>
    /// <remarks>
    /// Unpacked here and not by ASP.NET's middleware. That passes on an encoding it does not know, and
    /// every simulator's server would have to remember to add it.
    /// </remarks>
    internal static async Task<(T? Batch, IResult? Problem)> ReadAsync<T>(HttpContext context, CancellationToken ct)
        where T : class
    {
        string encoding = context.Request.Headers.ContentEncoding.ToString();
        bool compressed = string.Equals(encoding, "br", StringComparison.OrdinalIgnoreCase);
        if (!compressed && encoding.Length > 0)
        {
            return (null, Results.Problem(
                statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "Unsupported encoding",
                detail: $"A batch body can be compressed with 'br' or not at all, not with '{encoding}'."));
        }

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
            T? batch;
            if (compressed)
            {
                if (await UnpackAsync(context.Request.Body, ct).ConfigureAwait(false) is not { } unpacked)
                {
                    return (null, TooLarge());
                }

                batch = MessagePackSerializer.Deserialize<T>(unpacked.Span, TelemetryMessagePackOptions.Default);
            }
            else
            {
                batch = await MessagePackSerializer.DeserializeAsync<T>(
                    context.Request.Body, TelemetryMessagePackOptions.Default, ct).ConfigureAwait(false);
            }

            return (batch, batch is null ? Missing("batch") : null);
        }
        catch (MessagePackSerializationException ex)
        {
            return (null, Malformed(ex.Message));
        }
        catch (InvalidDataException ex)
        {
            return (null, Malformed(ex.Message));
        }
        catch (BadHttpRequestException)
        {
            return (null, TooLarge());
        }
    }

    /// <summary>Null when it unpacks to more than is accepted, which a few kilobytes can.</summary>
    /// <remarks>Not a BrotliStream, which takes a body that was cut short or goes on afterwards for a whole one.</remarks>
    private static async Task<ReadOnlyMemory<byte>?> UnpackAsync(Stream body, CancellationToken ct)
    {
        using var sent = new MemoryStream();
        await body.CopyToAsync(sent, ct).ConfigureAwait(false);

        return Unpack(sent.GetBuffer().AsSpan(0, (int)sent.Length));
    }

    private static ReadOnlyMemory<byte>? Unpack(ReadOnlySpan<byte> sent)
    {
        using var brotli = new BrotliDecoder();
        var unpacked = new ArrayBufferWriter<byte>(128 * 1024);
        while (true)
        {
            var status = brotli.Decompress(sent, unpacked.GetSpan(16 * 1024), out int read, out int written);
            sent = sent[read..];
            unpacked.Advance(written);
            if (unpacked.WrittenCount > MaxBytes)
            {
                return null;
            }

            switch (status)
            {
                case OperationStatus.Done when sent.IsEmpty:
                    return unpacked.WrittenMemory;
                case OperationStatus.DestinationTooSmall:
                    break;
                default:
                    throw new InvalidDataException("The body is not one whole piece of Brotli.");
            }
        }
    }

    private static IResult Malformed(string detail) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest, title: "Malformed batch", detail: detail);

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
