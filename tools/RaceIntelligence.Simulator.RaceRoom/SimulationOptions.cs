using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>What the race on the command line should be like. Anything else there goes to the collector.</summary>
internal record SimulationOptions : IValidatableObject
{
    /// <summary>How long the race lasts, in the game's own time.</summary>
    [Range(1, 240)]
    public double Minutes { get; init; } = 15;

    /// <summary>How fast the game's time passes. The telemetry stays as detailed as at 1.</summary>
    [Range(0.1, 20)]
    public double Speed { get; init; } = 1;

    /// <summary>The classes that take part, and how many cars of each.</summary>
    public string Cars { get; init; } = RaceRoom.Field.Usual;

    /// <summary>Which car sends its telemetry: a class, a certain car of it such as <c>LMP2:3</c>, or a type of car.</summary>
    public string? Drive { get; init; }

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

    public IReadOnlyList<FieldCar> Field => RaceRoom.Field.TryParse(Cars, out var cars, out var error) ? cars : throw new InvalidOperationException(error);

    /// <summary>The slot of the car that sends its telemetry.</summary>
    public int Driver => RaceRoom.Field.Find(Field, Drive)?.Slot ?? throw new InvalidOperationException($"There is no '{Drive}' in the race.");

    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!RaceRoom.Field.TryParse(Cars, out var cars, out var error))
        {
            yield return new ValidationResult($"--cars: {error}", [nameof(Cars)]);
        }
        else if (RaceRoom.Field.Find(cars, Drive) is null)
        {
            var there = cars.GroupBy(car => car.Class).Select(carClass =>
                $"{carClass.Key.Name}:1 to {carClass.Key.Name}:{carClass.Count()} ({string.Join(", ", carClass.Select(car => car.Model.Name).Distinct())})");
            yield return new ValidationResult($"--drive: there is no '{Drive}' in the race. There are {string.Join("; ", there)}.", [nameof(Drive)]);
        }
    }

    public static SimulationOptions From(string[] args) => From<SimulationOptions>(args);

    protected static T From<T>(string[] args)
        where T : SimulationOptions, new()
    {
        var options = new ConfigurationBuilder().AddCommandLine(args).Build().Get<T>() ?? new();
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
