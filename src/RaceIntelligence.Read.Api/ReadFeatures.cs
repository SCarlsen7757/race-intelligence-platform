using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Features.GetRecordingTrend;
using RaceIntelligence.Read.Api.Features.GetSession;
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

        // What one driver recorded.
        var recordings = app.MapGroup("/api/v1/recordings");
        recordings.MapListLaps();
        recordings.MapGetLapTelemetry();
        recordings.MapGetRecordingTrend();
        recordings.MapListSampledLaps();

        // What is the same for everybody who was in it.
        var sessions = app.MapGroup("/api/v1/sessions");
        sessions.MapListSessions();
        sessions.MapGetSession();
        sessions.MapGetTiming();
    }
}
