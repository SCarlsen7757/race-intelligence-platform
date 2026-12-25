using Microsoft.Extensions.Logging;
using RaceIntelligence.Collector;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Connectors.RaceRoom;
using RaceIntelligence.Live.RaceRoom;
using RaceIntelligence.RaceRoom.Telemetry;

// The connector reads a Windows shared-memory block. The projects themselves stay platform-neutral
// so the tests can run on Linux, which is why the warning is suppressed here and nowhere else.
#pragma warning disable CA1416
CollectorHost.Run<RaceRoomReading>(
    args,
    [
        // Storing is what the platform is for.
        new PluginCandidate(IngestOptions.PluginId, EnabledByDefault: true, () => new IngestPlugin<RaceRoomReading>()),
        // It shows this session to other people, which nobody should start doing because they updated.
        new PluginCandidate(LiveOptions.PluginId, EnabledByDefault: false, () => new LivePlugin<RaceRoomReading>
        {
            GameKey = RaceRoomGame.Identity.Key,
            Capabilities = (ulong)RaceRoomGame.Capabilities,
            Projection = new RaceRoomLiveProjection(),
        }),
    ],
    (options, standingsInterval, log) => new RaceRoomTelemetrySource(
        new RaceRoomConnectorOptions { PollInterval = options.PollInterval, StandingsInterval = standingsInterval },
        log.CreateLogger<RaceRoomTelemetrySource>()));
#pragma warning restore CA1416
