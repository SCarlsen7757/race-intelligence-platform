using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Features.GetRecording;
using RaceIntelligence.Read.Api.Features.GetRecordingTrend;
using RaceIntelligence.Read.Api.Features.GetTiming;
using RaceIntelligence.Read.Api.Features.ListLaps;
using RaceIntelligence.Read.Api.Features.ListRecordings;
using RaceIntelligence.Read.Api.Features.ListSampledLaps;

namespace RaceIntelligence.Read.Api;

public static class ReadFeatures
{
    public static void MapReadFeatures(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // What one driver recorded.
        var recordings = app.MapGroup("/api/v1/recordings");
        recordings.MapListRecordings();
        recordings.MapGetRecording();
        recordings.MapListLaps();
        recordings.MapGetLapTelemetry();
        recordings.MapGetRecordingTrend();
        recordings.MapListSampledLaps();

        // What is the same for everybody who was in it.
        app.MapGroup("/api/v1/sessions").MapGetTiming();
    }
}
