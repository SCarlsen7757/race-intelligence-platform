using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Rooms;

namespace RaceIntelligence.Web.Features.ListRooms;

internal static class ListRoomsEndpoint
{
    // Use the same JSON discriminator as the first frame on the viewing socket.
    internal static void MapListRooms(this WebApplication app) =>
        app.MapGet("/api/v1/live/rooms", (LiveRoomRegistry rooms) =>
            Results.Json<LiveViewMessage>(rooms.BuildRoomList(), LiveViewJson.Default))
            .RequireCors(LiveHubRegistration.DashboardCorsPolicy);
}
