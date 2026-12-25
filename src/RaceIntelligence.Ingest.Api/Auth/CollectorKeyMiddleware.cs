using System.Globalization;
using Microsoft.Extensions.Options;
using RaceIntelligence.Identity.Client;

namespace RaceIntelligence.Ingest.Api.Auth;

/// <summary>Marks the endpoints that need a collector key.</summary>
internal sealed class CollectorKeyRequired;

/// <summary>
/// Finds out which driver is uploading, and whether they may upload this simulator's sessions.
/// </summary>
/// <remarks>
/// Middleware rather than an endpoint filter, because a filter runs after the request body has been
/// read, and a stranger's body should not be read at all.
/// </remarks>
internal sealed class CollectorKeyMiddleware(RequestDelegate next, ICollectorKeys keys, IOptions<IngestApiOptions> options)
{
    private readonly string _gameKey = options.Value.GameKey;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<CollectorKeyRequired>() is null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var presented = context.Request.Headers[CollectorKeyFormat.HeaderName].ToString();
        switch (await keys.CheckAsync(presented, context.RequestAborted).ConfigureAwait(false))
        {
            case KeyAllowed { Owner: var owner } when owner.MayUpload(_gameKey):
                context.Items[typeof(CollectorOwner)] = owner;
                await next(context).ConfigureAwait(false);
                break;

            case KeyAllowed:
                await RefuseAsync(context, StatusCodes.Status403Forbidden, "This driver may not upload this simulator's sessions.").ConfigureAwait(false);
                break;

            case KeyRefused:
                await RefuseAsync(context, StatusCodes.Status401Unauthorized, "Missing or invalid API key.").ConfigureAwait(false);
                break;

            // The collector keeps its data and tries again after a 503. A 401 would end the session.
            case KeyCheckUnavailable:
                context.Response.Headers.RetryAfter = ((int)CollectorKeys.RetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                await RefuseAsync(context, StatusCodes.Status503ServiceUnavailable, "The key cannot be checked right now.").ConfigureAwait(false);
                break;
        }
    }

    private static Task RefuseAsync(HttpContext context, int status, string title) =>
        Results.Problem(statusCode: status, title: title).ExecuteAsync(context);
}

public static class CollectorKeyMiddlewareExtensions
{
    /// <summary>Checks collector keys. Every host needs it: without it, the ingest endpoints fail instead of opening.</summary>
    public static IApplicationBuilder UseCollectorKeys(this IApplicationBuilder app) => app.UseMiddleware<CollectorKeyMiddleware>();

    /// <summary>The driver who is uploading.</summary>
    internal static CollectorOwner GetCollector(this HttpContext context) =>
        context.Items[typeof(CollectorOwner)] as CollectorOwner
            ?? throw new InvalidOperationException("No collector key was checked. The host has to call UseCollectorKeys().");
}
