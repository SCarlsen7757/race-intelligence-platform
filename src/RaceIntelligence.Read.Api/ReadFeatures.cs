using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Features.GetSession;
using RaceIntelligence.Read.Api.Features.GetSessionTrend;
using RaceIntelligence.Read.Api.Features.GetTiming;
using RaceIntelligence.Read.Api.Features.ListLaps;
using RaceIntelligence.Read.Api.Features.ListSampledLaps;
using RaceIntelligence.Read.Api.Features.ListSessions;

namespace RaceIntelligence.Read.Api;

public static class ReadFeatures
{
    public static void MapReadFeatures(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1/sessions");
        group.MapListSessions();
        group.MapGetSession();
        group.MapListLaps();
        group.MapGetLapTelemetry();
        group.MapGetSessionTrend();
        group.MapGetTiming();
        group.MapListSampledLaps();
    }
}
