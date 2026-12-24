using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// What the game would report about one car: every channel, worked out from how the car moves. It is
/// simple physics. The values are believable and fit each other, and that is all they are for.
/// Wheels are in RaceRoom's order: front left, front right, rear left, rear right.
/// </summary>
internal sealed class CarTelemetry(Race race, RaceCar car, Guid sessionId)
{
    private const double FuelPerLap = 1.9;
    private const double AirTemperature = 24;
    private const double WheelRadius = 0.33;
    private const double WheelBase = 2.7;
    private const double FrontShare = 0.48;
    private const double SpringRate = 160_000;

    private static readonly double[] GearTops = [20, 29, 39, 50, 62, 76];

    private readonly double[] _tyre = [62, 60, 62, 60];
    private readonly double[] _brake = [180, 180, 150, 150];
    private readonly double[] _wear = new double[4];
    private readonly double[] _dirt = new double[4];
    private readonly double[] _load = new double[4];
    private readonly double[] _travel = [0.03, 0.03, 0.035, 0.035];
    private readonly double[] _travelSpeed = new double[4];
    private readonly double[] _slip = new double[4];

    private double _along;
    private double _side;
    private double _yawRate;
    private double _yawAcceleration;
    private double _throttle;
    private double _brakePedal;
    private double _fuel = FuelPerLap * (car.StopAfterLap + 2);
    private double _engine = 70;
    private double _oil = 82;
    private double _laneSeconds;
    private double _burnt;
    private int _lap;
    private int _stops;
    private long _number;

    /// <summary>The limits that RaceRoom gives with the tyres that are on the car.</summary>
    public static IReadOnlyList<OperatingWindow> Windows { get; } =
    [
        new(Corner.FrontLeft, 4, 85, 60, 100, 550, 275, 825),
        new(Corner.FrontRight, 4, 85, 60, 100, 550, 275, 825),
        new(Corner.RearLeft, 4, 85, 60, 100, 450, 225, 675),
        new(Corner.RearRight, 4, 85, 60, 100, 450, 225, 675),
    ];

    public static int IncidentPointsAllowed => 50;

    /// <summary>The most litres that a lap has taken so far, because that is what RaceRoom reports.</summary>
    public double MostBurntInALap { get; private set; }

    /// <summary>Follows the car through the step that it has just taken.</summary>
    public void Advance()
    {
        const double Step = Race.Step;
        var point = Circuit.Instance.PointAt(car.Distance);
        var speed = car.Speed;
        _along += (Math.Clamp(car.Acceleration, -25, 12) - _along) * 0.2;
        _side += (speed * speed * point.Curvature - _side) * 0.3;
        var yawRate = speed * point.Curvature;
        _yawAcceleration = (yawRate - _yawRate) / Step;
        _yawRate = yawRate;

        var needed = _along + Circuit.Drag(speed) + Circuit.Gravity * point.Slope;
        _throttle += (Math.Clamp(needed / (Circuit.EnginePull(speed) * 0.95), 0, 1) - _throttle) * 0.35;
        _brakePedal += (Math.Clamp(-needed / (Circuit.TyreHold(speed) * 0.85), 0, 1) - _brakePedal) * 0.35;
        if (speed < 0.1)
        {
            (_throttle, _brakePedal) = (0, 1);
        }

        var down = Circuit.Downforce(speed);
        for (var wheel = 0; wheel < 4; wheel++)
        {
            var front = wheel < 2;
            // Weight moves to the back when speeding up, and to the left when turning right.
            var load = Circuit.Mass * Circuit.Gravity * (front ? FrontShare : 1 - FrontShare) / 2
                + down * (front ? 0.42 : 0.58) / 2
                + (front ? -1 : 1) * 105 * _along
                + (wheel % 2 == 0 ? 1 : -1) * (front ? 185 : 160) * _side;
            _load[wheel] = Math.Max(150, load);
            var travel = (front ? 0.012 : 0.016) + _load[wheel] / SpringRate;
            _travelSpeed[wheel] = (travel - _travel[wheel]) / Step * 0.3 + _travelSpeed[wheel] * 0.7;
            _travel[wheel] = travel;

            _slip[wheel] = speed < 1 ? 0 : (front ? 0.001 : 0.012 * _throttle * Math.Min(3, 30 / speed)) - (front ? 0.055 : 0.03) * _brakePedal;
            var work = (0.5 + _load[wheel] / 8000) * (Math.Abs(_side) + 0.7 * Math.Abs(_along)) / 10 * Math.Min(1, speed / 15);
            _tyre[wheel] += (work * 1.25 - (_tyre[wheel] - AirTemperature) * 0.016) * Step;
            _wear[wheel] = Math.Min(1, _wear[wheel] + work * 0.00028 * Step);
            _dirt[wheel] = Math.Clamp(_dirt[wheel] + (car.StandsUntil > race.Time ? 0.2 : -0.05) * Step, 0, 1);
            _brake[wheel] += (_brakePedal * speed * (front ? 1.9 : 1.35) - (_brake[wheel] - AirTemperature) * 0.032) * Step;
        }

        if (car.CompletedLaps > _lap)
        {
            (_lap, MostBurntInALap, _burnt) = (car.CompletedLaps, Math.Max(MostBurntInALap, _burnt), 0);
        }

        var burnt = FuelPerLap / Circuit.Instance.LapTime * (0.25 + 1.3 * _throttle) * Step;
        _fuel -= burnt;
        _burnt += burnt;
        _engine += (86 + 8 * _throttle - speed * 0.06 - _engine) * 0.02 * Step;
        _oil += (98 + 10 * _throttle - _oil) * 0.02 * Step;
        _laneSeconds = car.InPitLane ? _laneSeconds + Step : _laneSeconds;
        if (car.Stood > 0 && car.Stood >= car.StopSeconds && _stops == 0)
        {
            _stops = 1;
            Array.Clear(_wear);
            Array.Fill(_tyre, 58);
            _fuel += FuelPerLap * Math.Max(0, race.ExpectedLaps - car.CompletedLaps - 1);
        }

        _fuel = Math.Max(1, _fuel);
    }

    public RaceRoomTelemetrySample ToSample(DateTimeOffset at, double gameTime)
    {
        var point = Circuit.Instance.PointAt(car.Distance);
        var speed = car.Speed;
        var place = car.Place;
        var gear = Array.FindIndex(GearTops, top => speed < top * 0.96) is >= 0 and var found ? found : GearTops.Length - 1;
        var rpm = Math.Max(1500, speed / GearTops[gear] * 7300);
        var steering = Math.Clamp((WheelBase * point.Curvature + 0.0015 * _side) * 3.2, -1, 1);
        var roll = -_side * 0.0016;
        var pitch = -_along * 0.0011;
        var order = race.Order(car);
        var yellow = race.Yellow[car.Sector - 1];
        var blue = !car.InPitLane && order.Any(other =>
            other.Distance - car.Distance > Circuit.Instance.Length / 2 && Behind(other) is > 0 and < 60);
        var late = race.Time / race.Seconds;
        var window = race.PitWindowOf(car);

        return new RaceRoomTelemetrySample
        {
            SessionId = sessionId,
            Timestamp = at,
            SequenceNumber = _number++,
            SimulationTime = gameTime,
            LapNumber = car.CompletedLaps + 1,
            Sector = car.Sector,
            Speed = (float)speed,
            Throttle = (float)_throttle,
            Brake = (float)_brakePedal,
            Clutch = speed < 2 ? 1 : 0,
            Steering = (float)steering,
            Gear = speed < 0.1 ? (short)0 : (short)(gear + 1),
            EngineRpm = (float)rpm,
            FuelLeft = (float)_fuel,
            Position = (short)(1 + order.TakeWhile(other => other != car).Count()),
            TrackPositionFraction = (float)place,

            TyreGripFl = GripOf(0), TyreGripFr = GripOf(1), TyreGripRl = GripOf(2), TyreGripRr = GripOf(3),
            TyreLoadNewtonsFl = (float)_load[0], TyreLoadNewtonsFr = (float)_load[1], TyreLoadNewtonsRl = (float)_load[2], TyreLoadNewtonsRr = (float)_load[3],
            TyreDirtFl = (float)_dirt[0], TyreDirtFr = (float)_dirt[1], TyreDirtRl = (float)_dirt[2], TyreDirtRr = (float)_dirt[3],
            TyreFlatspotFl = 0, TyreFlatspotFr = 0, TyreFlatspotRl = 0, TyreFlatspotRr = 0,
            TyreSurfaceMaterialFl = 1, TyreSurfaceMaterialFr = 1, TyreSurfaceMaterialRl = 1, TyreSurfaceMaterialRr = 1,
            // Negative when driving forwards, as RaceRoom reports it.
            TyreRotationRadiansPerSecondFl = -RotationOf(0), TyreRotationRadiansPerSecondFr = -RotationOf(1),
            TyreRotationRadiansPerSecondRl = -RotationOf(2), TyreRotationRadiansPerSecondRr = -RotationOf(3),
            WheelSpeedFl = WheelSpeedOf(0), WheelSpeedFr = WheelSpeedOf(1), WheelSpeedRl = WheelSpeedOf(2), WheelSpeedRr = WheelSpeedOf(3),
            TyrePressureFl = PressureOf(0), TyrePressureFr = PressureOf(1), TyrePressureRl = PressureOf(2), TyrePressureRr = PressureOf(3),
            TyreWearFl = (float)_wear[0], TyreWearFr = (float)_wear[1], TyreWearRl = (float)_wear[2], TyreWearRr = (float)_wear[3],
            TyreTempFlInner = TreadOf(0, 1), TyreTempFlMiddle = TreadOf(0, 0), TyreTempFlOuter = TreadOf(0, -1),
            TyreTempFrInner = TreadOf(1, 1), TyreTempFrMiddle = TreadOf(1, 0), TyreTempFrOuter = TreadOf(1, -1),
            TyreTempRlInner = TreadOf(2, 1), TyreTempRlMiddle = TreadOf(2, 0), TyreTempRlOuter = TreadOf(2, -1),
            TyreTempRrInner = TreadOf(3, 1), TyreTempRrMiddle = TreadOf(3, 0), TyreTempRrOuter = TreadOf(3, -1),
            TyreTypeFront = 1, TyreTypeRear = 1, TyreSubtypeFront = 4, TyreSubtypeRear = 4,

            BrakeTempFl = (float)_brake[0], BrakeTempFr = (float)_brake[1], BrakeTempRl = (float)_brake[2], BrakeTempRr = (float)_brake[3],
            BrakePressureFl = (float)(_brakePedal * 8.2), BrakePressureFr = (float)(_brakePedal * 8.2),
            BrakePressureRl = (float)(_brakePedal * 5.9), BrakePressureRr = (float)(_brakePedal * 5.9),
            BrakeBias = 0.42f,

            SuspensionTravelFl = (float)_travel[0], SuspensionTravelFr = (float)_travel[1], SuspensionTravelRl = (float)_travel[2], SuspensionTravelRr = (float)_travel[3],
            SuspensionVelocityFl = (float)_travelSpeed[0], SuspensionVelocityFr = (float)_travelSpeed[1],
            SuspensionVelocityRl = (float)_travelSpeed[2], SuspensionVelocityRr = (float)_travelSpeed[3],
            RideHeightFl = (float)(0.09 - _travel[0]), RideHeightFr = (float)(0.09 - _travel[1]),
            RideHeightRl = (float)(0.115 - _travel[2]), RideHeightRr = (float)(0.115 - _travel[3]),
            CamberFl = CamberOf(0), CamberFr = CamberOf(1), CamberRl = CamberOf(2), CamberRr = CamberOf(3),
            ThirdSpringTravelFront = (float)((_travel[0] + _travel[1]) / 2), ThirdSpringTravelRear = (float)((_travel[2] + _travel[3]) / 2),
            ThirdSpringVelocityFront = (float)((_travelSpeed[0] + _travelSpeed[1]) / 2), ThirdSpringVelocityRear = (float)((_travelSpeed[2] + _travelSpeed[3]) / 2),
            FrontRollAngle = (float)(roll * 0.9), RearRollAngle = (float)(roll * 1.1),
            FrontWingHeight = (float)(0.1 - (_travel[0] + _travel[1]) / 2),

            WorldPositionX = point.X, WorldPositionY = point.Y, WorldPositionZ = point.Z,
            LocalVelocityLongitudinal = (float)speed, LocalVelocityLateral = (float)(-_side * 0.02), LocalVelocityVertical = (float)(speed * point.Slope),
            AccelerationLongitudinal = (float)_along, AccelerationLateral = (float)_side, AccelerationVertical = (float)(_travelSpeed[0] * 2),
            GforceLongitudinal = (float)(_along / Circuit.Gravity), GforceLateral = (float)(_side / Circuit.Gravity), GforceVertical = (float)(1 + _travelSpeed[0] * 2 / Circuit.Gravity),
            OrientationPitch = (float)(Math.Atan(point.Slope) + pitch), OrientationYaw = (float)Math.IEEERemainder(point.Heading, 2 * Math.PI), OrientationRoll = (float)roll,
            AngularAccelerationPitch = 0, AngularAccelerationYaw = (float)_yawAcceleration, AngularAccelerationRoll = 0,
            PitchRate = (float)((_travelSpeed[0] - _travelSpeed[2]) / WheelBase), YawRate = (float)_yawRate, RollRate = (float)((_travelSpeed[1] - _travelSpeed[0]) / 1.65),
            DownforceNewtons = (float)Circuit.Downforce(speed),
            EngineTorqueNewtonMetres = (float)(_throttle * Circuit.EnginePull(speed) * Circuit.Mass * speed / (rpm * Math.PI / 30)),
            SteeringForce = (float)(_side * 1.1), SteeringForcePercent = (float)Math.Clamp(Math.Abs(_side) * 4, 0, 100),

            EngineTempCelsius = (float)_engine, EngineOilTempCelsius = (float)_oil,
            EngineOilPressureKpa = (float)(180 + rpm * 0.03), FuelPressureKpa = 58.5f,
            TurboPressureBar = (float)(0.2 + 0.8 * _throttle),
            EngineMapSetting = 2, EngineBrakeSetting = 1,
            BatteryStateOfChargePercent = (float)(70 + 10 * Math.Sin(place * 2 * Math.PI)),
            VirtualEnergyLeftMj = (float)(_fuel * 32), VirtualEnergyCapacityMj = 3200, VirtualEnergyPerLapMj = (float)(FuelPerLap * 32),

            AbsSetting = 4, AbsActive = _brakePedal > 0.93 && speed > 12,
            TractionControlSetting = 4, TractionControlActive = _throttle > 0.93 && speed < 28 && Math.Abs(_side) > 4,
            TractionControlPercent = 75, ControlType = 0,

            PushToPassAvailable = 0, PushToPassEngaged = 0, PushToPassAmountLeft = 0,
            PushToPassEngagedTimeLeftSeconds = 0, PushToPassWaitTimeLeftSeconds = 0,
            DrsEquipped = 0, DrsAvailable = 0, DrsEngaged = 0,
            DrsActivationsLeft = 0, DrsActivationsUnlimited = false, DrsActivationsTotal = 0,

            PitWindowStatus = (short)window.Status, PitWindowStart = window.Start, PitWindowEnd = window.End,
            PitState = (short)car.PitLane, PitAction = car.PitLane is Core.Sessions.PitLaneState.Stopped ? 6 : 0,
            PitStopsPerformed = car.Stops, PitTotalDurationSeconds = (float)_laneSeconds, PitElapsedTimeSeconds = (float)car.Stood,

            FlagYellow = Flag(yellow), FlagBlue = Flag(blue), FlagBlack = 0, FlagGreen = Flag(race.Time < 10),
            FlagCheckered = Flag(car.FinishedAt is not null), FlagWhite = Flag(race.SecondsLeft == 0 && car.FinishedAt is null),
            FlagBlackAndWhite = 0,

            // 1 is whole.
            DamageEngine = 1, DamageTransmission = 1, DamageAerodynamics = late > 0.55 ? 0.82f : 1, DamageSuspension = late > 0.55 ? 0.94f : 1,
            IncidentPoints = (late > 0.2 ? 3 : 0) + (late > 0.55 ? 4 : 0), MaxIncidentPoints = IncidentPointsAllowed,
            CutTrackWarnings = car.CompletedLaps / 5,
        };

        // Metres on the track from another car to this one.
        double Behind(RaceCar other) => (car.Place - other.Place + 1) % 1 * Circuit.Instance.Length;

        float WheelSpeedOf(int wheel) => (float)(speed * (1 + _slip[wheel]));
        float RotationOf(int wheel) => (float)(speed * (1 + _slip[wheel]) / WheelRadius);
        float PressureOf(int wheel) => (float)(150 * (_tyre[wheel] + 273) / (AirTemperature + 273));
        float GripOf(int wheel) => (float)Math.Clamp(0.985 - _wear[wheel] * 0.6 - _dirt[wheel] * 0.2 - Math.Abs(_tyre[wheel] - 85) * 0.0012, 0, 1);

        // Camber makes the inside warmer, and turning warms the outside of the tyre that carries the car.
        float TreadOf(int wheel, int edge) => (float)(_tyre[wheel] + edge * (2.6 - (wheel % 2 == 0 ? 1 : -1) * _side * 0.18));

        // Radians, and negative when the top leans in.
        float CamberOf(int wheel) => (float)((wheel < 2 ? -0.058 : -0.040) - (wheel % 2 == 0 ? 1 : -1) * roll * 0.8);
    }

    private static short Flag(bool shown) => shown ? (short)1 : (short)0;
}
