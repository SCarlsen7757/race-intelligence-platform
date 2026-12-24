namespace RaceIntelligence.Simulator.RaceRoom;

internal enum IncidentKind
{
    /// <summary>Stands beside the track for a while, with a yellow sector.</summary>
    Spin,

    /// <summary>Stands beside the track and does not go on.</summary>
    Retirement,

    /// <summary>Is missing from the timing for a while.</summary>
    LostConnection,
    Penalty,
}

/// <param name="Slot">The car.</param>
/// <param name="At">Seconds since the start.</param>
/// <param name="Seconds">How long it lasts.</param>
internal sealed record Incident(int Slot, IncidentKind Kind, double At, double Seconds = 0);

/// <param name="GridPlace">0 starts first.</param>
/// <param name="Pace">1 is as fast as the car can go.</param>
/// <param name="StopAfterLap">0 is no stop.</param>
/// <param name="StopSeconds">How long it stands still in its stop.</param>
internal sealed record Entry(int Slot, string Name, string ClassId, int GridPlace, double Pace, int StopAfterLap, double StopSeconds);

/// <summary>Everything about a race that is decided before it starts.</summary>
internal sealed record RacePlan
{
    public const string FastClass = "1703";
    public const string SlowClass = "253";

    /// <summary>The driver whose name says that the race is simulated.</summary>
    public const int SimulatedSlot = 11;

    private const int FastCars = 19;
    private const int AllCars = 30;

    private static readonly string[] FirstNames = ["Ada", "Ben", "Cleo", "Dan", "Eva", "Finn", "Gina", "Hugo", "Ida", "Jon"];
    private static readonly string[] LastNames =
    [
        "Ashford", "Berg", "Castellanos", "Dietrich", "Eriksen", "Fontaine", "Garcia", "Hoffmann", "Ivanov", "Jansen",
        "Keller", "Lindqvist", "Moreau", "Nakamura", "Olsen", "Petrov", "Quist", "Rossi", "Schmidt", "Tanaka",
        "Ulrich", "Virtanen", "Weber", "Xavier", "Yilmaz", "Zimmermann", "Bianchi", "Smith", "Smits", "van der Berg",
    ];

    /// <summary>How long the race lasts, before the last lap is finished.</summary>
    public required double Seconds { get; init; }

    public required Draw Draw { get; init; }

    public required IReadOnlyList<Entry> Entries { get; init; }

    public required IReadOnlyList<Incident> Incidents { get; init; }

    /// <summary>Whether a lap of a car does not count, for the screens that must leave it out.</summary>
    public required Func<int, int, bool> IsInvalid { get; init; }

    public int ExpectedLaps => LapsIn(Seconds);

    public static RacePlan For(SimulationOptions options) => options.Scenario switch
    {
        Scenario.Demo => Demo(options.Minutes * 60),
        _ => Random(options.Minutes * 60, options.Seed),
    };

    /// <summary>
    /// Always the same race, with everything that a screen has to cope with: spins with a yellow sector, a
    /// retirement, a lost connection, a penalty, and a third lap that counts for nobody.
    /// </summary>
    public static RacePlan Demo(double seconds) => new()
    {
        Seconds = seconds,
        Draw = new Draw(0),
        Entries =
        [
            .. Enumerable.Range(0, AllCars).Select(slot => new Entry(
                slot, NameOf(slot), ClassOf(slot), slot, UsualPace(slot),
                LapOfStop(seconds, 0.35 + slot * 7 % 10 * 0.03), 7 + slot % 5)),
        ],
        Incidents =
        [
            new(17, IncidentKind.Spin, 0.25 * seconds, 6),
            new(5, IncidentKind.Spin, 0.72 * seconds, 4),
            new(25, IncidentKind.Retirement, 0.45 * seconds, 14),
            new(8, IncidentKind.LostConnection, 0.6 * seconds, 25),
            new(4, IncidentKind.Penalty, 0.5 * seconds),
        ],
        IsInvalid = (_, lap) => lap == 3,
    };

    /// <summary>Another race for every seed, by the same drivers.</summary>
    public static RacePlan Random(double seconds, int seed)
    {
        var draw = new Draw(seed);
        var pace = Enumerable.Range(0, AllCars)
            .Select(slot => UsualPace(slot) + draw.Between(-0.006, 0.006, Purpose.Pace, slot)).ToArray();
        // The faster class in front, and in a class about as fast as they are. Nobody qualifies perfectly.
        var grid = Enumerable.Range(0, AllCars).OrderBy(ClassOf)
            .ThenByDescending(slot => pace[slot] + draw.Between(-0.004, 0.004, Purpose.GridPlace, slot)).ToList();
        return new RacePlan
        {
            Seconds = seconds,
            Draw = draw,
            Entries =
            [
                .. Enumerable.Range(0, AllCars).Select(slot => new Entry(
                    slot, NameOf(slot), ClassOf(slot), grid.IndexOf(slot), pace[slot],
                    LapOfStop(seconds, draw.Between(0.33, 0.66, Purpose.StopLap, slot)),
                    draw.Between(6, 13, Purpose.StopSeconds, slot))),
            ],
            Incidents = [.. Enumerable.Range(0, AllCars).SelectMany(Happens)],
            IsInvalid = (slot, lap) => draw.At(Purpose.InvalidLap, slot, lap) < 0.05,
        };

        IEnumerable<Incident> Happens(int slot)
        {
            if (Drawn(Purpose.Spin, 0.2) is { } spin)
            {
                yield return new(slot, IncidentKind.Spin, spin, draw.Between(3, 9, Purpose.HowLong, slot));
            }

            if (Drawn(Purpose.Retirement, 0.05) is { } end)
            {
                yield return new(slot, IncidentKind.Retirement, end, 14);
            }

            if (Drawn(Purpose.LostConnection, 0.04) is { } lost)
            {
                yield return new(slot, IncidentKind.LostConnection, lost, draw.Between(5, 40, Purpose.HowLong, slot, 1));
            }

            if (Drawn(Purpose.Penalty, 0.08) is { } penalty)
            {
                yield return new(slot, IncidentKind.Penalty, penalty);
            }

            double? Drawn(Purpose kind, double chance) => draw.At(kind, slot) < chance
                ? draw.Between(0.05, 0.95, Purpose.When, slot, (int)kind) * seconds
                : null;
        }
    }

    private static string ClassOf(int slot) => slot < FastCars ? FastClass : SlowClass;

    private static string NameOf(int slot) => slot == SimulatedSlot ? "Simulated" : $"{FirstNames[slot % 10]} {LastNames[slot]}";

    private static double UsualPace(int slot) => slot < FastCars ? 0.985 - slot * 0.0014 : 0.915 - (slot - FastCars) * 0.002;

    private static int LapsIn(double seconds) => Math.Max(2, (int)(seconds / Circuit.Instance.LapTime) + 1);

    private static int LapOfStop(double seconds, double share)
    {
        var laps = LapsIn(seconds);
        return Math.Clamp((int)Math.Round(laps * share), 1, Math.Max(1, laps - 1));
    }
}
