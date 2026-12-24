using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Transport;

namespace RaceIntelligence.Web.Features.WatchSession;

internal static class WatchSessionEndpoint
{
    internal static void MapWatchSession(this WebApplication app) =>
        app.Map("/live/view", ViewAsync);

    private static async Task ViewAsync(HttpContext context, ViewerSession session)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var webSocket = await context.WebSockets.AcceptWebSocketAsync(LiveCompression.Accept).ConfigureAwait(false);

        // A much smaller cap than a publisher's: a viewer only ever sends two tiny commands, and
        // this endpoint is the one anybody on the internet can open.
        await using var socket = new WebSocketLiveSocket(webSocket, LiveViewJson.MaxCommandBytes);

        await session.RunAsync(socket, context.RequestAborted).ConfigureAwait(false);
    }
}
