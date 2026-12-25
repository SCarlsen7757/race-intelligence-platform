using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.Api.Features.AcceptsSimulated;
using RaceIntelligence.Ingest.Api.Features.CreateRecording;
using RaceIntelligence.Ingest.Api.Features.RecordLap;
using RaceIntelligence.Ingest.Api.Features.UpdateRecording;
using RaceIntelligence.Ingest.Api.Features.UploadTelemetryBatch;
using RaceIntelligence.Ingest.Api.Features.UploadTimingBatch;

namespace RaceIntelligence.Ingest.Api;

public static class IngestFeatures
{
    /// <param name="services">The services of the host.</param>
    /// <param name="configuration">Has the <c>Ingest</c> section.</param>
    /// <param name="gameKey">The simulator that this host is for.</param>
    public static IServiceCollection AddIngestApiOptions(this IServiceCollection services, IConfiguration configuration, string gameKey)
    {
        services.AddOptions<IngestApiOptions>()
            .Bind(configuration.GetSection(IngestApiOptions.SectionName))
            .Configure(options => options.GameKey = gameKey)
            .ValidateOnStart();
        return services;
    }

    /// <summary>Maps the ingest endpoints for the simulator whose sample type is <typeparamref name="TSample"/>.</summary>
    public static void MapIngestFeatures<TSample>(this IEndpointRouteBuilder app)
        where TSample : class, ITelemetrySample
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1/recordings").WithMetadata(new CollectorKeyRequired());
        group.MapCreateRecording();
        app.MapGroup("").WithMetadata(new CollectorKeyRequired()).MapAcceptsSimulated();

        var recording = group.MapGroup("/{id:guid}").AddEndpointFilter<OwnRecordingFilter>();
        recording.MapUpdateRecording();
        recording.MapRecordLap();
        recording.MapUploadTelemetryBatch<TSample>();
        recording.MapUploadTimingBatch();
    }
}
