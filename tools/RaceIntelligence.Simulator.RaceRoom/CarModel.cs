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

    public required string Name { get; init; }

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

    public string Id => $"simulated-{Name.ToLowerInvariant().Replace(' ', '-')}";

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

/// <param name="Id">A number, like RaceRoom's own, but not one that it uses.</param>
internal sealed record CarClass(string Name, string Id, IReadOnlyList<CarModel> Models)
{
    private static readonly CarModel Prototype = new()
    {
        Name = "Oreca 07",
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
        Name = "Ferrari 499P",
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
        Name = "Ferrari 296",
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
        SpringRate = 105_000,
        FrontHeight = 0.09,
        RearHeight = 0.115,
        HasAbs = true,
        TyreStrain = 1.2,
        Tank = 110,
        BrakeOptimum = 550,
    };

    /// <summary>The fastest first.</summary>
    public static IReadOnlyList<CarClass> All { get; } =
    [
        new("Hypercar", "900001",
        [
            Hyper,
            Hyper with { Name = "Porsche 963", Mass = 1125, DownforceFactor = 3.25, DragFactor = 0.79, MaxRpm = 8200, WheelBase = 3.15 },
            Hyper with { Name = "Toyota GR010", Mass = 1130, Power = 485_000, DownforceFactor = 3.15, DragFactor = 0.77, MaxRpm = 8400 },
        ]),
        new("LMP2", "900002", [Prototype]),
        new("LMGT3", "900003",
        [
            Gt,
            Gt with { Name = "Porsche 911 GT3 R", Mass = 1380, Traction = 6.6, DownforceFactor = 1.5, DragFactor = 0.61, MaxRpm = 9200, WheelBase = 2.51 },
            Gt with { Name = "Corvette Z06", Mass = 1395, Power = 378_000, DownforceFactor = 1.52, DragFactor = 0.64, MaxRpm = 7500, WheelBase = 2.72 },
        ]),
    ];
}
