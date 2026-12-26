namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// One type of car. The numbers are chosen so that the car is roughly like the real one and its class is as
/// fast as it should be against the others. They are not measured, and say nothing about the real car.
/// </summary>
internal sealed record CarModel
{
    public const double Gravity = 9.81;

    /// <summary>What a litre of fuel does at the wheels.</summary>
    public const double JoulesPerLitre = 10_000_000;

    public const double KilogramsPerLitre = 0.75;

    /// <summary>RaceRoom's own, as every id here.</summary>
    public required int Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Those with an ordinary number on them. The others have none, or one that begins with a zero.</summary>
    public required IReadOnlyList<Livery> Liveries { get; init; }

    /// <summary>With the driver, in kilograms.</summary>
    public required double Mass { get; init; }

    /// <summary>Watts at the wheels.</summary>
    public required double Power { get; init; }

    /// <summary>How much the tyres hold for the weight on them.</summary>
    public required double Grip { get; init; }

    /// <summary>Newtons for the square of the speed in metres per second.</summary>
    public required double DownforceFactor { get; init; }
    public required double DragFactor { get; init; }

    /// <summary>How hard it can pull away, in metres per second squared.</summary>
    public required double Traction { get; init; }

    /// <summary>The speed at which each gear reaches the highest engine speed, in metres per second.</summary>
    public required IReadOnlyList<double> GearTops { get; init; }
    public required double MaxRpm { get; init; }

    public required double CentreOfGravity { get; init; }
    public required double WheelBase { get; init; }

    /// <summary>Newtons for each metre that a wheel moves up.</summary>
    public required double SpringRate { get; init; }

    /// <summary>How high it is above the road with its springs unloaded, in metres.</summary>
    public required double FrontHeight { get; init; }
    public required double RearHeight { get; init; }

    /// <summary>Litres.</summary>
    public required double Tank { get; init; }

    /// <summary>Megajoules in a full battery. Null for a car without one.</summary>
    public double? Battery { get; init; }
    public required bool HasAbs { get; init; }

    /// <summary>How much heat and wear the tyres get from the same load. Those of a car with much downforce are made for it.</summary>
    public required double TyreStrain { get; init; }

    /// <summary>The temperature that the front brakes like best. The rear ones like it a little cooler.</summary>
    public required float BrakeOptimum { get; init; }

    public double TopSpeed => GearTops[^1] * 0.97;

    /// <summary>The first gear is 0.</summary>
    public int GearAt(double speed)
    {
        var gear = 0;
        while (gear < GearTops.Count - 1 && speed >= GearTops[gear] * 0.96)
        {
            gear++;
        }

        return gear;
    }

    public double Downforce(double speed) => DownforceFactor * speed * speed;

    /// <summary>What air and rolling take away, in metres per second squared.</summary>
    public double Drag(double speed) => 0.15 + DragFactor * speed * speed / Mass;

    /// <summary>What the engine can add, before drag.</summary>
    public double EnginePull(double speed) => Math.Min(Traction, Power / (Mass * Math.Max(speed, 1)));

    /// <summary>What the brakes do with the pedal pressed all the way, if the tyres hold it.</summary>
    public double FullBrake => 1.1 * TyreHold(TopSpeed * 0.8);

    /// <summary>What the tyres can take in any direction, in metres per second squared.</summary>
    public double TyreHold(double speed) => Grip * (Gravity + Downforce(speed) / Mass);
}

/// <param name="Number">What is painted on it.</param>
internal sealed record Livery(int Number, int Id);

/// <param name="Name">What it is chosen by.</param>
/// <param name="Level">0 for the fastest. Those with the same one are as fast as each other, and race each other for places.</param>
internal sealed record CarClass(string Name, int Id, int Level, IReadOnlyList<CarModel> Models)
{
    private static readonly CarModel Prototype = new()
    {
        Id = 11342,
        Name = "Mazda RT24 P DPi",
        Liveries =
        [
            new(1, 11344), new(4, 11943), new(5, 11944), new(6, 11945), new(7, 11946), new(8, 11947),
            new(9, 11948), new(10, 11949), new(11, 11950), new(12, 11951), new(13, 11952),
            new(20, 11953), new(30, 11954), new(60, 11955), new(61, 11956), new(62, 11957),
            new(77, 11958), new(88, 11959), new(99, 11960), new(2, 11978), new(3, 11979),
            new(14, 11980), new(55, 11985), new(70, 12008),
        ],
        Mass = 1035,
        Power = 385_000,
        Grip = 1.56,
        DownforceFactor = 2.9,
        DragFactor = 0.76,
        Traction = 7.6,
        GearTops = [24, 35, 47, 60, 74, 90],
        MaxRpm = 8600,
        CentreOfGravity = 0.31,
        WheelBase = 3.0,
        SpringRate = 170_000,
        FrontHeight = 0.082,
        RearHeight = 0.098,
        HasAbs = false,
        TyreStrain = 0.72,
        Tank = 75,
        BrakeOptimum = 620,
    };

    private static readonly CarModel Hyper = Prototype with
    {
        Id = 13169,
        Name = "Porsche 963",
        Liveries =
        [
            new(38, 13171), new(4, 13216), new(5, 13217), new(6, 13218), new(85, 13219),
            new(99, 13220), new(75, 13224), new(59, 13230),
        ],
        Mass = 1120,
        Power = 480_000,
        Grip = 1.6,
        DownforceFactor = 3.2,
        DragFactor = 0.78,
        Traction = 8.6,
        GearTops = [22, 31, 41, 52, 64, 78, 94],
        MaxRpm = 8300,
        WheelBase = 3.1,
        SpringRate = 185_000,
        Tank = 90,
        Battery = 4,
        BrakeOptimum = 640,
    };

    private static readonly CarModel Gt = new()
    {
        Id = 12405,
        Name = "Ferrari 296 GT3",
        Liveries =
        [
            new(1, 12407), new(47, 12472), new(62, 12473), new(19, 12477), new(26, 12479),
            new(30, 12481), new(8, 12484), new(51, 12492), new(52, 12493), new(21, 12494),
            new(20, 12508), new(34, 12545), new(88, 12550), new(6, 12552),
        ],
        Mass = 1385,
        Power = 370_000,
        Grip = 1.42,
        DownforceFactor = 1.55,
        DragFactor = 0.63,
        Traction = 6.2,
        GearTops = [20, 29, 39, 50, 62, 78],
        MaxRpm = 7800,
        CentreOfGravity = 0.45,
        WheelBase = 2.66,
        SpringRate = 112_000,
        FrontHeight = 0.09,
        RearHeight = 0.115,
        HasAbs = true,
        TyreStrain = 1.08,
        Tank = 110,
        BrakeOptimum = 550,
    };

    private static readonly CarModel Porsche = Gt with
    {
        Id = 12090,
        Name = "Porsche 911 GT3 R (992)",
        Liveries =
        [
            new(91, 12096), new(77, 12103), new(53, 12109), new(16, 12115), new(80, 12116),
            new(92, 12117), new(44, 12118), new(24, 12206), new(911, 12208), new(96, 12266),
            new(25, 12316), new(33, 12543), new(5, 12901), new(10, 12910), new(38, 13204),
            new(2, 13517),
        ],
        Mass = 1380,
        Traction = 6.6,
        DownforceFactor = 1.5,
        DragFactor = 0.61,
        MaxRpm = 9200,
        WheelBase = 2.51,
    };

    private static readonly CarModel Mercedes = Gt with
    {
        Id = 13164,
        Name = "Mercedes-AMG GT3 2020 DTM",
        Liveries = [new(84, 13166), new(22, 13168), new(24, 13180), new(48, 13201)],
        MaxRpm = 7600,
        WheelBase = 2.63,
    };

    /// <summary>The fastest first.</summary>
    public static IReadOnlyList<CarClass> All { get; } =
    [
        new("Hypercar", 13129, 0,
        [
            Hyper,
            Hyper with
            {
                Id = 13126,
                Name = "BMW M Hybrid V8",
                Liveries =
                [
                    new(20, 13128), new(15, 13207), new(25, 13228),
                ],
                Mass = 1125,
                DownforceFactor = 3.25,
                DragFactor = 0.79,
                MaxRpm = 8200,
                WheelBase = 3.15,
            },
            Hyper with
            {
                Id = 13137,
                Name = "Lamborghini SC63",
                Liveries =
                [
                    new(1, 13199), new(19, 13210), new(63, 13211), new(2, 13241),
                ],
                Mass = 1130,
                Power = 485_000,
                DownforceFactor = 3.15,
                DragFactor = 0.77,
                MaxRpm = 8400,
            },
        ]),
        new("DPi", 12003, 1, [Prototype]),
        new("GTR3", 1703, 2,
        [
            Gt,
            Porsche,
            Gt with
            {
                Id = 6174,
                Name = "Callaway Corvette C7 GT3-R",
                Liveries =
                [
                    new(31, 6515), new(69, 6516), new(77, 6517), new(13, 6518), new(1, 8580), new(53, 9798),
                    new(87, 9799), new(21, 10341), new(19, 10478), new(20, 10479),
                ],
                Mass = 1395,
                Power = 378_000,
                DownforceFactor = 1.52,
                DragFactor = 0.64,
                MaxRpm = 7500,
                WheelBase = 2.72,
            },
        ]),
        // The same cars for RaceRoom's DTM seasons, which are classes of their own there.
        new("DTM24", 12770, 2,
        [
            Gt with { Id = 12792, Name = "Ferrari 296 GT3 DTM", Liveries = [new(14, 12809), new(69, 12844)] },
            Porsche with { Id = 12807, Name = "Porsche 911 GT3 R (992) DTM", Liveries = [new(90, 12812), new(91, 12826)] },
            Mercedes with { Id = 12800, Liveries = [new(4, 12811), new(130, 12821), new(36, 12833), new(22, 12834)] },
        ]),
        new("DTM25", 13136, 2,
        [
            Gt with { Id = 13141, Name = "Ferrari 296 GT3 DTM", Liveries = [new(10, 13143), new(14, 13144), new(69, 13145)] },
            Porsche with { Id = 13150, Name = "Porsche 911 GT3 R (992) DTM", Liveries = [new(90, 13152), new(91, 13153), new(92, 13158)] },
            Mercedes,
        ]),
        new("DTM26", 13571, 2,
        [
            Porsche with { Id = 13572, Name = "Porsche 911 GT3 R (992.2) DTM", Liveries = [new(29, 13574), new(90, 13601), new(91, 13602)] },
            Gt with { Id = 13594, Name = "Lamborghini Temerario GT3 DTM", Liveries = [new(10, 13609), new(19, 13614), new(63, 13615), new(130, 13596)], MaxRpm = 8000 },
            Mercedes with { Id = 13597, Liveries = [new(80, 13599), new(48, 13608), new(84, 13612), new(22, 13616)] },
        ]),
    ];
}
