using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web.Features.ListRooms;

internal static class ListRoomsEndpoint
{
    // Use the same JSON discriminator as the first frame on the viewing socket. A hub that doesn't know the sessions yet
    // doesn't say that there are none.
    internal static void MapListRooms(this WebApplication app) =>
        app.MapGet("/live/rooms", (LiveRoomCopies copies) => copies.List is { } list
            ? Results.Json<LiveViewMessage>(list, LiveViewJson.Default)
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
}
