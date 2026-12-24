using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.Api.Features.AcceptsSimulated;
using RaceIntelligence.Ingest.Api.Features.CreateSession;
using RaceIntelligence.Ingest.Api.Features.RecordLap;
using RaceIntelligence.Ingest.Api.Features.UpdateSession;
using RaceIntelligence.Ingest.Api.Features.UploadTelemetryBatch;
using RaceIntelligence.Ingest.Api.Features.UploadTimingBatch;

namespace RaceIntelligence.Ingest.Api;

public static class IngestFeatures
{
    /// <summary>Maps the ingest endpoints for the simulator whose sample type is <typeparamref name="TSample"/>.</summary>
    public static void MapIngestFeatures<TSample>(this IEndpointRouteBuilder app)
        where TSample : class, ITelemetrySample
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1/sessions").WithMetadata(new CollectorKeyRequired());
        group.MapCreateSession();
        app.MapGroup("").WithMetadata(new CollectorKeyRequired()).MapAcceptsSimulated();

        var session = group.MapGroup("/{id:guid}").AddEndpointFilter<OwnSessionFilter>();
        session.MapUpdateSession();
        session.MapRecordLap();
        session.MapUploadTelemetryBatch<TSample>();
        session.MapUploadTimingBatch();
    }
}
