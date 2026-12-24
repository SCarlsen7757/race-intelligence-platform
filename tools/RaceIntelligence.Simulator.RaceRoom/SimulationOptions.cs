using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>What the race on the command line should be like. Anything else there goes to the collector.</summary>
internal sealed record SimulationOptions
{
    /// <summary>How long the race lasts, in the game's own time.</summary>
    [Range(1, 240)]
    public double Minutes { get; init; } = 15;

    /// <summary>How fast the game's time passes. The telemetry stays as detailed as at 1.</summary>
    [Range(0.1, 20)]
    public double Speed { get; init; } = 1;

    /// <summary>Which of the 30 cars sends its telemetry. Number 12 is the driver called "Simulated".</summary>
    [Range(1, 30)]
    public int Driver { get; init; } = RacePlan.SimulatedSlot + 1;

    /// <summary>The same number gives the same race again.</summary>
    [Range(0, int.MaxValue)]
    public int Seed { get; init; } = System.Random.Shared.Next(1_000_000);

    [EnumDataType(typeof(Scenario))]
    public Scenario Scenario { get; init; } = Scenario.Random;

    /// <summary>What the race is reported as.</summary>
    [EnumDataType(typeof(RaceRoomSession))]
    public RaceRoomSession Session { get; init; } = RaceRoomSession.Race;

    /// <summary>
    /// When the race began. Two simulators with the same one, and the same seed, are two drivers in the same
    /// race. One that starts later joins it where it is by then. A race that would be over by now is driven
    /// from its beginning.
    /// </summary>
    public DateTimeOffset? Start { get; init; }

    /// <summary>What the game's clock shows at the start, because no two games agree about it.</summary>
    [Range(0, 1_000_000)]
    public double Clock { get; init; } = 60;

    public static SimulationOptions From(string[] args)
    {
        var options = new ConfigurationBuilder().AddCommandLine(args).Build().Get<SimulationOptions>() ?? new();
        Validator.ValidateObject(options, new ValidationContext(options), validateAllProperties: true);
        return options;
    }
}

internal enum Scenario
{
    /// <summary>Another race for every seed.</summary>
    Random,

    /// <summary>Always the same race, in which everything happens that a screen has to cope with.</summary>
    Demo,
}

/// <summary>RaceRoom's own names and numbers, which are what a session is stored and shown with.</summary>
internal enum RaceRoomSession
{
    Practice = 0,
    Qualify = 1,
    Race = 2,
    Warmup = 3,
}
