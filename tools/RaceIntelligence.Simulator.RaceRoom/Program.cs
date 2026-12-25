using RaceIntelligence.Collector;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Live.RaceRoom;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Simulator.RaceRoom;

if (args is ["fill", .. var settings])
{
    return await FillCommand.RunAsync(settings);
}

var options = SimulationOptions.From(CollectorCommandLine.Expand(args));
Console.WriteLine(options.Session is SessionChoice.Endless
    ? $"One weekend after another, with seed {options.Seed}."
    : options.Scenario is Scenario.Random
    ? $"This race is number {options.Seed}. --seed {options.Seed} drives it again."
    : $"This is the {options.Scenario} race.");
CollectorHost.Run<RaceRoomReading>(
    args,
    [
        // Off unless asked for, so that a simulated race does not end up among real sessions by accident.
        new PluginCandidate(IngestOptions.PluginId, EnabledByDefault: false, () => new SimulatedIngestPlugin()),
        new PluginCandidate(LiveOptions.PluginId, EnabledByDefault: true, () => new LivePlugin<RaceRoomReading>
        {
            GameKey = RaceRoomGame.Identity.Key,
            Capabilities = (ulong)RaceRoomGame.Capabilities,
            Projection = new RaceRoomLiveProjection(),
        }),
    ],
    (_, standingsInterval, _) => new SimulatedRaceSource(options, standingsInterval, TimeProvider.System));
return 0;
