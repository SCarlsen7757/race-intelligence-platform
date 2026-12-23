using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.Api.Features.CreateSession;
using RaceIntelligence.Ingest.Api.Features.RecordLap;
using RaceIntelligence.Ingest.Api.Features.UpdateSession;
using RaceIntelligence.Ingest.Api.Features.UploadTelemetryBatch;

namespace RaceIntelligence.Ingest.Api;

public static class IngestFeatures
{
    /// <summary>Maps the ingest endpoints for the simulator whose sample type is <typeparamref name="TSample"/>.</summary>
    public static void MapIngestFeatures<TSample>(this IEndpointRouteBuilder app)
        where TSample : class, ITelemetrySample
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1/sessions").AddEndpointFilter<ApiKeyFilter>();
        group.MapCreateSession();
        group.MapUpdateSession();
        group.MapRecordLap();
        group.MapUploadTelemetryBatch<TSample>();
    }
}
