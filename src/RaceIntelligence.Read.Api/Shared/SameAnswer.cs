using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace RaceIntelligence.Read.Api.Shared;

/// <summary>
/// Lets a browser keep a large answer. It asks every time whether the answer is still the same, and only gets it again when
/// it isn't.
/// </summary>
/// <remarks>
/// The answer is always made, and its tag is a hash of all of it. So "you have it already" is only ever said of exactly the
/// same bytes. Going by something that is quicker to find, such as the number of samples, would save the database the work,
/// but would show old values when one was changed.
/// </remarks>
public static class SameAnswer
{
    /// <summary>
    /// The largest answer to do this for, in bytes. It is kept in memory until it is sent. The pages ask for a few megabytes at
    /// once, and an answer above this is written to the network as it is made.
    /// </summary>
    internal const int Most = 16 * 1024 * 1024;

    public static RouteHandlerBuilder NotSentTwice(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(async (context, next) =>
            await TagAsync(context.HttpContext, await next(context).ConfigureAwait(false)).ConfigureAwait(false));

    private static async Task<object?> TagAsync(HttpContext context, object? answer)
    {
        if (answer is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK } or not IValueHttpResult { Value: not null })
        {
            return answer;
        }

        // Kept until it is sent, because writing it twice made the first visit a tenth slower.
        var value = ((IValueHttpResult)answer).Value!;
        var json = context.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        using var written = new Kept();
        try
        {
            await JsonSerializer
                .SerializeAsync(written, value, json.GetTypeInfo(value.GetType()), context.RequestAborted)
                .ConfigureAwait(false);
        }
        catch (TooLargeException)
        {
            return answer;
        }

        var body = written.GetBuffer().AsMemory(0, (int)written.Length);

        // Weak, because the same answer is compressed in several ways.
        var tag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(body.Span))}\"", isWeak: true);
        var headers = context.Response.GetTypedHeaders();
        headers.ETag = tag;
        headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        if (!context.Request.GetTypedHeaders().IfNoneMatch.Any(known => known.Compare(tag, useStrongComparison: false)))
        {
            return Results.Bytes(body, "application/json; charset=utf-8");
        }

        // The compression says this for an answer with a body, and not for one without.
        context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
        return Results.StatusCode(StatusCodes.Status304NotModified);
    }

    /// <summary>Memory that refuses more than <see cref="Most"/>.</summary>
    private sealed class Kept : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Length + buffer.Length > Most)
            {
                throw new TooLargeException();
            }

            return base.WriteAsync(buffer, cancellationToken);
        }
    }

    private sealed class TooLargeException : Exception;
}
