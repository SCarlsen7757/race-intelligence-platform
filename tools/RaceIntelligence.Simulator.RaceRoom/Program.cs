using RaceIntelligence.Collector;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Collector.RaceRoom;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Simulator.RaceRoom;

var options = SimulationOptions.From(CollectorCommandLine.Expand(args));
CollectorHost.Run<RaceRoomReading>(
    args,
    [
        // Off unless asked for, so that a simulated race does not end up among real sessions by accident.
        new PluginCandidate(IngestOptions.PluginId, EnabledByDefault: false, () => new IngestPlugin<RaceRoomReading>()),
        new PluginCandidate(LiveOptions.PluginId, EnabledByDefault: true, () => new LivePlugin<RaceRoomReading>
        {
            GameKey = RaceRoomGame.Identity.Key,
            Capabilities = (ulong)SimulatedRaceSource.Declared,
            Projection = new RaceRoomLiveProjection(),
        }),
    ],
    (_, standingsInterval) => new SimulatedRaceSource(options, standingsInterval, TimeProvider.System));
