using RaceIntelligence.Read.RaceRoom.Features.ListOperatingWindows;

namespace RaceIntelligence.Read.RaceRoom;

/// <summary>What only RaceRoom has to read, beside what every simulator has.</summary>
internal static class RaceRoomReadFeatures
{
    internal static void MapRaceRoomReadFeatures(this IEndpointRouteBuilder app) => app.MapListOperatingWindows();
}
