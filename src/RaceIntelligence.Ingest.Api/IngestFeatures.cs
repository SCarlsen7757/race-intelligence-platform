using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.Api.Features.CreateSession;
using RaceIntelligence.Ingest.Api.Features.RecordLap;
using RaceIntelligence.Ingest.Api.Features.UpdateSession;
using RaceIntelligence.Ingest.Api.Features.UploadTelemetryBatch;

namespace RaceIntelligence.Ingest.Api;

public static class IngestFeatures
{
    public static void MapIngestFeatures(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1/sessions").AddEndpointFilter<ApiKeyFilter>();
        group.MapCreateSession();
        group.MapUpdateSession();
        group.MapRecordLap();
        group.MapUploadTelemetryBatch();
    }
}
