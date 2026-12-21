using Microsoft.Extensions.Options;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Transport;

namespace RaceIntelligence.Web.Features.PublishTelemetry;

internal static class PublishTelemetryEndpoint
{
    internal static void MapPublishTelemetry(this WebApplication app) =>
        app.Map("/live/publish", PublishAsync);

    private static async Task PublishAsync(
        HttpContext context,
        LiveApiKeyGate apiKeyGate,
        PublisherSession session,
        IOptions<LiveHubOptions> options)
    {
        // Checked before the upgrade is accepted. Once the socket has been accepted the response is
        // already committed and there is no longer a 401 to return.
        if (!apiKeyGate.IsValid(context.Request.Headers[LiveApiKeyGate.HeaderName]))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var webSocket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        await using var socket = new WebSocketLiveSocket(webSocket, options.Value.MaxPublisherMessageBytes);

        await session.RunAsync(socket, context.RequestAborted).ConfigureAwait(false);
    }
}
