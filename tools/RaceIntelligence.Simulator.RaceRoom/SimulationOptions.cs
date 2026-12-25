using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>What the race on the command line should be like. Anything else there goes to the collector.</summary>
internal record SimulationOptions : IValidatableObject
{
    /// <summary>How long the race lasts, in the game's own time. In a weekend, practice and qualifying take half of it each.</summary>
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

    /// <summary>Which game server the race is on. Another one has other people in it and another race.</summary>
    [Range(1, 9)]
    public int Server { get; init; } = 1;

    /// <summary>What everything in the race follows from.</summary>
    public int RaceSeed => unchecked(Seed + (Server - 1) * 7919) & int.MaxValue;

    [EnumDataType(typeof(Scenario))]
    public Scenario Scenario { get; init; } = Scenario.Random;

    [EnumDataType(typeof(SessionChoice))]
    public SessionChoice Session { get; init; } = SessionChoice.Race;

    /// <summary>The name of a circuit. <c>null</c> is the usual one.</summary>
    public string? Track { get; init; }

    /// <summary>
    /// When the race began. Two simulators with the same one, and the same seed, are two drivers in the same
    /// race. One that starts later joins it where it is by then. A race that would be over by now is driven
    /// from its beginning. When there is no end to the weekends it is when the very first one began.
    /// </summary>
    public DateTimeOffset? Start { get; init; }

    /// <summary>What the game's clock shows at the start, because no two games agree about it.</summary>
    [Range(0, 1_000_000)]
    public double Clock { get; init; } = 60;

    /// <summary>The slot of a driver who still has the name from before they changed it.</summary>
    public int? EarlierNameOf { get; internal init; }

    public Circuit Circuit => Track is null ? Circuit.Usual : Circuit.Find(Track) ?? throw new InvalidOperationException($"There is no track '{Track}'.");

    /// <summary>What is driven after each other, and for how many seconds.</summary>
    public IReadOnlyList<(RaceRoomSession Kind, double Seconds)> Sessions => Session switch
    {
        SessionChoice.Weekend or SessionChoice.Endless =>
        [
            (RaceRoomSession.Practice, Minutes * 30), (RaceRoomSession.Qualify, Minutes * 30), (RaceRoomSession.Race, Minutes * 60),
        ],
        SessionChoice.Practice => [(RaceRoomSession.Practice, Minutes * 60)],
        SessionChoice.Qualify => [(RaceRoomSession.Qualify, Minutes * 60)],
        SessionChoice.Warmup => [(RaceRoomSession.Warmup, Minutes * 60)],
        _ => [(RaceRoomSession.Race, Minutes * 60)],
    };

    /// <summary>One of many weekends: each has its own seed, and the next track unless one is chosen.</summary>
    public virtual SimulationOptions Number(int number) => this with
    {
        // No two seeds have a weekend in common.
        Seed = unchecked(Seed * 1009 + number) & int.MaxValue,
        Track = TrackOf(number).Name,
    };

    /// <summary>
    /// Which of the weekends without an end is on, when it began and when the next one does. It only depends on the clock, so everybody
    /// with the same options agrees about it, whenever they start.
    /// </summary>
    public (int Number, DateTimeOffset Began, DateTimeOffset Next) Now(DateTimeOffset now)
    {
        var first = (Start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).ToUniversalTime();
        var lengths = Circuit.All.Select((_, number) => Longest(TrackOf(number))).ToList();
        var seconds = Math.Max(0, (now - first).TotalSeconds);
        var rounds = (long)(seconds / lengths.Sum());
        var number = (int)rounds * lengths.Count;
        var began = rounds * lengths.Sum();
        for (; seconds >= began + lengths[number % lengths.Count]; number++)
        {
            began += lengths[number % lengths.Count];
        }

        return (number, first + TimeSpan.FromSeconds(began), first + TimeSpan.FromSeconds(began + lengths[number % lengths.Count]));
    }

    /// <summary>Whole seconds in which a weekend is certainly over. How long it really takes shows only when it is driven.</summary>
    private int Longest(Circuit circuit)
    {
        var laps = Field.Select(car => circuit.IdealLapOf(car.Model).Seconds).ToList();
        // Somebody begins a slow lap just before the time runs out. In a race the leader may do so first.
        var last = 1.2 * laps.Max() + 5;
        return (int)Math.Ceiling(Sessions.Sum(session => session.Seconds + last + (session.Kind is RaceRoomSession.Race ? laps.Max() : 0) + Weekend.Break));
    }

    private Circuit TrackOf(int number) => Track is null ? Circuit.All[number % Circuit.All.Count] : Circuit;

    public IReadOnlyList<FieldCar> Field => RaceRoom.Field.TryParse(Cars, out var cars, out var error) ? cars : throw new InvalidOperationException(error);

    /// <summary>The slot of the car that sends its telemetry.</summary>
    public int Driver => RaceRoom.Field.Find(Field, Drive)?.Slot ?? throw new InvalidOperationException($"There is no '{Drive}' in the race.");

    /// <summary>The slots of the cars that the game drives.</summary>
    public virtual IReadOnlySet<int> Computers => Field.Where(car => car.IsComputer).Select(car => car.Slot).ToHashSet();

    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Session is SessionChoice.Endless && Speed != 1)
        {
            yield return new ValidationResult("--speed: weekends without an end follow the clock, so they can only run at 1.", [nameof(Speed)]);
        }

        if (Track is not null && Circuit.Find(Track) is null)
        {
            yield return new ValidationResult($"--track: there is no '{Track}'. There are {string.Join(", ", Circuit.All.Select(circuit => circuit.Name))}.", [nameof(Track)]);
        }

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
        else if (Computers.Contains(Driver))
        {
            // Everybody else in the race would still see a computer driver there.
            yield return new ValidationResult($"--drive: the game drives '{Drive}' itself. Choose the car before or after it.", [nameof(Drive)]);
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

internal enum SessionChoice
{
    Race,
    Practice,
    Qualify,
    Warmup,

    /// <summary>Practice, qualifying, and a race that starts in the order of the qualifying.</summary>
    Weekend,

    /// <summary>One weekend after another. Which one is on follows from the clock.</summary>
    Endless,
}

/// <summary>RaceRoom's own names and numbers, which are what a session is stored and shown with.</summary>
internal enum RaceRoomSession
{
    Practice = 0,
    Qualify = 1,
    Race = 2,
    Warmup = 3,
}
