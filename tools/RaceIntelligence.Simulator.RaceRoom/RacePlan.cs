namespace RaceIntelligence.Simulator.RaceRoom;

internal enum IncidentKind
{
    /// <summary>Stands beside the track for a while, with a yellow sector. Drivers also spin by themselves.</summary>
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

/// <param name="Car">Its slot is also the slot of the driver.</param>
/// <param name="GridPlace">0 starts first.</param>
internal sealed record Entry(FieldCar Car, string Name, int GridPlace, DriverStyle Style, Strategy Strategy);

/// <summary>Everything about a race that is decided before it starts.</summary>
internal sealed record RacePlan
{
    private static readonly string[] FirstNames = ["Ada", "Ben", "Cleo", "Dan", "Eva", "Finn", "Gina", "Hugo", "Ida", "Jon", "Kim"];
    private static readonly string[] LastNames =
    [
        "Ashford", "Berg", "Castellanos", "Dietrich", "Eriksen", "Fontaine", "Garcia", "Hoffmann", "Ivanov", "Jansen",
        "Keller", "Lindqvist", "Moreau", "Nakamura", "Olsen", "Petrov", "Quist", "Rossi", "Schmidt", "Tanaka",
        "Ulrich", "Virtanen", "Weber", "Xavier", "Yilmaz", "Zimmermann", "Bianchi", "Smith", "Smits", "van der Berg",
        "Almeida", "Brandt", "Costa", "Dubois", "Evans", "Fischer", "Gruber", "Horvat", "Iversen", "Johansson",
        "Kowalski", "Larsen", "Meyer", "Novak", "Okafor", "Pereira", "Quinn", "Ricci", "Svensson", "Tremblay",
        "Usman", "Visser", "Walsh", "Xu", "Young", "Zeman", "Baker", "Hansen", "Silva", "de Vries",
    ];

    /// <summary>How long the race lasts, before the last lap is finished.</summary>
    public required double Seconds { get; init; }

    public required Draw Draw { get; init; }

    public required IReadOnlyList<Entry> Entries { get; init; }

    public required IReadOnlyList<Incident> Incidents { get; init; }

    /// <summary>Counts for nobody, for the screens that must leave it out.</summary>
    public int? InvalidLap { get; init; }

    public Circuit Circuit { get; init; } = Circuit.Usual;

    public RaceRoomSession Kind { get; init; } = RaceRoomSession.Race;

    /// <param name="kind">One of the sessions of the options.</param>
    /// <param name="grid">The slots, first to last, if there was a qualifying.</param>
    public static RacePlan For(SimulationOptions options, RaceRoomSession kind, double seconds, IReadOnlyList<int>? grid = null)
    {
        var demo = options.Scenario is Scenario.Demo;
        var plan = (kind, demo) switch
        {
            (RaceRoomSession.Race, true) => Demo(seconds, options.Field, options.Circuit),
            (RaceRoomSession.Race, false) => Random(seconds, options.Field, options.RaceSeed, options.Circuit),
            _ => Runs(seconds, options.Field, demo ? 0 : options.RaceSeed, options.Circuit, kind),
        };
        return plan with
        {
            Entries =
            [
                .. plan.Entries.Select(entry => entry with
                {
                    Name = NameOf(entry.Car, options.Server, options.EarlierNameOf == entry.Car.Slot),
                    GridPlace = grid?.ToList().IndexOf(entry.Car.Slot) ?? entry.GridPlace,
                    Style = demo ? entry.Style with { Mistakes = 0 } : entry.Style,
                }),
            ],
        };
    }

    /// <summary>
    /// Always the same race, with everything that a screen has to cope with: spins with a yellow sector, a
    /// retirement, a lost connection, a penalty, and a third lap that counts for nobody. A small field has
    /// fewer of them.
    /// </summary>
    public static RacePlan Demo(double seconds, IReadOnlyList<FieldCar> cars, Circuit? circuit = null) => new()
    {
        Seconds = seconds,
        Circuit = circuit ?? Circuit.Usual,
        Draw = new Draw(0),
        Entries =
        [
            .. cars.Select(car => new Entry(
                car, NameOf(car), car.Slot, DriverStyle.Of(car.Slot, UsualPace(car, cars)) with { Mistakes = 0 },
                Strategy.For(circuit ?? Circuit.Usual, seconds, car.Model, 0.35 + car.Slot * 7 % 10 * 0.03, 0, _ => 5 + car.Slot % 5))),
        ],
        Incidents =
        [
            .. ((Incident[])
            [
                new(17, IncidentKind.Spin, 0.25 * seconds, 6),
                new(5, IncidentKind.Spin, 0.72 * seconds, 4),
                new(25, IncidentKind.Retirement, 0.45 * seconds, 14),
                new(8, IncidentKind.LostConnection, 0.6 * seconds, 25),
                new(4, IncidentKind.Penalty, 0.5 * seconds),
            ]).Where(incident => incident.Slot < cars.Count),
        ],
        InvalidLap = 3,
    };

    /// <summary>Another race for every seed, by the same drivers.</summary>
    public static RacePlan Random(double seconds, IReadOnlyList<FieldCar> cars, int seed, Circuit? circuit = null)
    {
        var draw = new Draw(seed);
        // The faster classes first, and among equals about as fast as they are. Nobody qualifies perfectly.
        var grid = cars.GroupBy(car => car.Class.Level)
            .SelectMany(equals => equals.OrderByDescending(car => PaceOf(car, cars, draw) + draw.Between(-0.004, 0.004, Purpose.GridPlace, car.Slot)))
            .ToList();
        return new RacePlan
        {
            Seconds = seconds,
            Circuit = circuit ?? Circuit.Usual,
            Draw = draw,
            Entries =
            [
                .. cars.Select(car => new Entry(
                    car, NameOf(car), grid.IndexOf(car), DriverStyle.Of(car.Slot, PaceOf(car, cars, draw)),
                    Strategy.For(
                        circuit ?? Circuit.Usual, seconds, car.Model, draw.Between(0.33, 0.66, Purpose.StopLap, car.Slot),
                        // Not worth it in a short race.
                        seconds >= 1500 && draw.At(Purpose.ExtraStop, car.Slot) < 0.3 ? 1 : 0,
                        stop => draw.Between(4, 9, Purpose.StopSeconds, car.Slot, stop)))),
            ],
            Incidents = [.. cars.SelectMany(car => Happens(car.Slot))],
        };

        IEnumerable<Incident> Happens(int slot)
        {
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

    /// <summary>
    /// Practice or qualifying, by the drivers of the race with the same seed. Everybody goes for the fastest
    /// lap. In practice the runs are longer, and differ more.
    /// </summary>
    public static RacePlan Runs(double seconds, IReadOnlyList<FieldCar> cars, int seed, Circuit circuit, RaceRoomSession kind)
    {
        var race = new Draw(seed);
        var draw = race with { Part = 1 + (int)kind };
        var qualify = kind is RaceRoomSession.Qualify;
        return new RacePlan
        {
            Seconds = seconds,
            Circuit = circuit,
            Kind = kind,
            Draw = draw,
            Entries =
            [
                .. cars.Select(car => new Entry(
                    car, NameOf(car), car.Slot, DriverStyle.Of(car.Slot, PaceOf(car, cars, race)),
                    Strategy.Runs(
                        circuit, seconds, car.Model,
                        run => qualify ? 2 : (int)draw.Between(2, 7, Purpose.RunLaps, car.Slot, run),
                        run => run == 0 ? draw.Between(3, qualify ? 40 : 60, Purpose.RunPause, car.Slot) : draw.Between(40, 110, Purpose.RunPause, car.Slot, run)))),
            ],
            Incidents = [],
        };
    }

    private static double PaceOf(FieldCar car, IReadOnlyList<FieldCar> cars, Draw race) =>
        UsualPace(car, cars) + race.Between(-0.009, 0.009, Purpose.Pace, car.Slot);

    // Nobody is on two servers. A family name can be, but not with the same first name.
    private static string NameOf(FieldCar car, int server = 1, bool earlier = false)
    {
        var family = (car.Slot + (server - 1) * 30) % LastNames.Length;
        var name = $"{FirstNames[(family + server - 1) % FirstNames.Length]} {LastNames[family]}";
        return earlier ? $"{name} Racing" : name;
    }

    /// <summary>The first of a class is its best driver. A large class has as good ones as a small one.</summary>
    private static double UsualPace(FieldCar car, IReadOnlyList<FieldCar> cars) =>
        0.985 - (car.Number - 1) * Math.Min(0.003, 0.06 / cars.Count(other => other.Class == car.Class));
}
