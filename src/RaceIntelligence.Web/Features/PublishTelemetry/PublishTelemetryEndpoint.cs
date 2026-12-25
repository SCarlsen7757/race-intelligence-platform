using Microsoft.Extensions.Options;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Transport;

namespace RaceIntelligence.Web.Features.PublishTelemetry;

internal static class PublishTelemetryEndpoint
{
    internal static void MapPublishTelemetry(this WebApplication app) =>
        app.Map("/live/publish", PublishAsync).RequireRateLimiting(LiveHubRegistration.PublishRateLimit);

    private static async Task PublishAsync(
        HttpContext context,
        ICollectorKeys keys,
        PublisherSession session,
        IOptions<LiveHubOptions> options)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Checked before the socket is accepted, because afterwards there is no status left to answer with.
        var key = context.Request.Headers[CollectorKeyFormat.HeaderName].ToString();
        if (ReplayPass.From(key, options.Value.ReplayKeys) is { } replay)
        {
            await RunAsync(replay).ConfigureAwait(false);
            return;
        }

        var check = await keys.CheckAsync(key, context.RequestAborted).ConfigureAwait(false);
        if (check is not KeyAllowed { Owner: var owner })
        {
            context.Response.StatusCode = check is KeyRefused
                ? StatusCodes.Status401Unauthorized
                : StatusCodes.Status503ServiceUnavailable;
            return;
        }

        await RunAsync(new CollectorPass(key, owner)).ConfigureAwait(false);

        async Task RunAsync(PublisherPass pass)
        {
            using var webSocket = await context.WebSockets.AcceptWebSocketAsync(LiveCompression.AcceptCollector).ConfigureAwait(false);
            await using var socket = new WebSocketLiveSocket(webSocket, options.Value.MaxPublisherMessageBytes);
            await session.RunAsync(socket, pass, context.RequestAborted).ConfigureAwait(false);
        }
    }
}
