using RaceIntelligence.Collector;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Collector.RaceRoom;
using RaceIntelligence.Connectors.RaceRoom;
using RaceIntelligence.RaceRoom.Telemetry;

// The connector reads a Windows shared-memory block. The projects themselves stay platform-neutral
// so the tests can run on Linux, which is why the warning is suppressed here and nowhere else.
#pragma warning disable CA1416
CollectorHost.Run<RaceRoomReading>(
    args,
    [
        new PluginCandidate(IngestOptions.PluginId, EnabledByDefault: true, () => new IngestPlugin<RaceRoomReading>()),
        new PluginCandidate(LiveOptions.PluginId, EnabledByDefault: false, () => new LivePlugin<RaceRoomReading>
        {
            GameKey = RaceRoomGame.Identity.Key,
            Capabilities = (ulong)RaceRoomTelemetrySource.DeclaredCapabilities,
            Projection = new RaceRoomLiveProjection(),
        }),
    ],
    (options, standingsInterval) => new RaceRoomTelemetrySource(new RaceRoomConnectorOptions
    {
        PollInterval = options.PollInterval,
        StandingsInterval = standingsInterval,
    }));
#pragma warning restore CA1416
