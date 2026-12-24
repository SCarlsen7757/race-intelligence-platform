using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// What the game would report about one car: every channel, worked out from how the car moves. It is
/// simple physics. The values are believable and fit each other, and that is all they are for.
/// Wheels are in RaceRoom's order: front left, front right, rear left, rear right.
/// </summary>
internal sealed class CarTelemetry(Race race, RaceCar car)
{
    private const double JoulesPerLitre = CarModel.JoulesPerLitre;

    // The game gives a new distance on the track only this often, and the same one in between.
    private const double SecondsOfAPlace = 0.025;
    private const double AirTemperature = 24;
    private const double WheelRadius = 0.33;
    private const double TrackWidth = 1.65;
    private const double FrontShare = 0.48;

    // What the electric motor adds and takes, in megawatts.
    private const double MotorPower = 0.2;

    private readonly CarModel _model = car.Model;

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
    private double _fuel = car.Fuel;
    private double _charge = 0.7 * (car.Model.Battery ?? 0);
    private double _engine = 70;
    private double _oil = 82;
    private double _laneSeconds;
    private double _burnt;
    private int _lap;
    private int _stops;
    private long _number;

    // The last two places that the game has given, and when.
    private (double Time, double Distance) _place = (0, car.Distance);
    private (double Time, double Distance) _placeBefore = (0, car.Distance);

    /// <summary>The limits that RaceRoom gives with the tyres that are on the car.</summary>
    public IReadOnlyList<OperatingWindow> Windows =>
    [
        WindowOf(Corner.FrontLeft, _model.BrakeOptimum), WindowOf(Corner.FrontRight, _model.BrakeOptimum),
        WindowOf(Corner.RearLeft, _model.BrakeOptimum - 100), WindowOf(Corner.RearRight, _model.BrakeOptimum - 100),
    ];

    public static int IncidentPointsAllowed => 50;

    /// <summary>The most litres that a lap has taken so far, because that is what RaceRoom reports.</summary>
    public double MostBurntInALap { get; private set; }

    /// <summary>Follows the car through the step that it has just taken.</summary>
    public void Advance()
    {
        const double Step = Race.Step;
        while (_place.Time + SecondsOfAPlace <= race.Time + 1e-9)
        {
            _placeBefore = _place;
            var time = _place.Time + SecondsOfAPlace;
            _place = (time, car.Distance - car.Speed * Math.Max(0, race.Time - time));
        }

        var point = Circuit.Instance.PointAt(car.Distance);
        var speed = car.Speed;
        _along += (Math.Clamp(car.Acceleration, -25, 12) - _along) * Share(0.2);
        _side += (speed * speed * point.Curvature - _side) * Share(0.3);
        var yawRate = speed * point.Curvature;
        _yawAcceleration = (yawRate - _yawRate) / Step;
        _yawRate = yawRate;

        var needed = _along + _model.Drag(speed) + CarModel.Gravity * point.Slope;
        _throttle += (Math.Clamp(needed / (_model.EnginePull(speed) * 0.95), 0, 1) - _throttle) * Share(0.35);
        _brakePedal += (Math.Clamp(-needed / (_model.TyreHold(speed) * 0.85), 0, 1) - _brakePedal) * Share(0.35);
        if (speed < 0.1)
        {
            (_throttle, _brakePedal) = (0, 1);
        }

        var down = _model.Downforce(speed);
        var along = _model.Mass * _model.CentreOfGravity / (2 * _model.WheelBase) * _along;
        var aside = _model.Mass * _model.CentreOfGravity / TrackWidth * _side;
        for (var wheel = 0; wheel < 4; wheel++)
        {
            var front = wheel < 2;
            // Weight moves to the back when speeding up, and to the left when turning right.
            var load = _model.Mass * CarModel.Gravity * (front ? FrontShare : 1 - FrontShare) / 2
                + down * (front ? 0.42 : 0.58) / 2
                + (front ? -1 : 1) * along
                + (wheel % 2 == 0 ? 1 : -1) * (front ? 0.535 : 0.465) * aside;
            _load[wheel] = Math.Max(150, load);
            var travel = (front ? 0.012 : 0.016) + _load[wheel] / _model.SpringRate;
            _travelSpeed[wheel] += ((travel - _travel[wheel]) / Step - _travelSpeed[wheel]) * Share(0.3);
            _travel[wheel] = travel;

            _slip[wheel] = speed < 1 ? 0 : (front ? 0.001 : 0.012 * _throttle * Math.Min(3, 30 / speed)) - (front ? 0.055 : 0.03) * _brakePedal;
            var work = _model.TyreStrain * (0.5 + _load[wheel] / 8000) * (Math.Abs(_side) + 0.7 * Math.Abs(_along)) / 10 * Math.Min(1, speed / 15);
            _tyre[wheel] += (work * 1.25 - (_tyre[wheel] - AirTemperature) * 0.016) * Step;
            _wear[wheel] = Math.Min(1, _wear[wheel] + work * 0.00028 * Step);
            _dirt[wheel] = Math.Clamp(_dirt[wheel] + (car.StandsUntil > race.Time ? 0.2 : -0.05) * Step, 0, 1);
            _brake[wheel] += (_brakePedal * speed * (front ? 1.9 : 1.35) * _model.BrakeOptimum / 550 - (_brake[wheel] - AirTemperature) * 0.032) * Step;
        }

        if (car.CompletedLaps > _lap)
        {
            (_lap, MostBurntInALap, _burnt) = (car.CompletedLaps, Math.Max(MostBurntInALap, _burnt), 0);
        }

        // A little also burns without throttle.
        var burnt = Math.Max(0.03, _throttle) * _model.EnginePull(speed) * _model.Mass * Math.Max(speed, 20) / JoulesPerLitre * Step;
        _fuel -= burnt;
        _burnt += burnt;
        _engine += (86 + 8 * _throttle - speed * 0.06 - _engine) * 0.02 * Step;
        _oil += (98 + 10 * _throttle - _oil) * 0.02 * Step;
        _laneSeconds = car.InPitLane ? _laneSeconds + Step : _laneSeconds;
        if (_stops < car.Serviced)
        {
            var stop = car.PitStops[_stops++];
            Array.Clear(_wear);
            Array.Fill(_tyre, 58);
            _fuel += stop.Litres;
        }

        _fuel = Math.Clamp(_fuel, 1, _model.Tank);
        if (_model.Battery is { } battery)
        {
            // It is filled while braking, and empties on the straights until little is left.
            var used = _throttle > 0.95 && speed > 45 ? Math.Clamp(_charge / battery * 4 - 0.8, 0, 1) : -Math.Min(1, _brakePedal * 2.5);
            _charge = Math.Clamp(_charge - used * MotorPower * Step, 0, battery);
        }
    }

    /// <param name="sessionId">The session that it belongs to.</param>
    /// <param name="at">The time of the sample.</param>
    /// <param name="gameTime">The same in the game's own time.</param>
    /// <param name="ago">Seconds from then to the step that the race has just taken.</param>
    public RaceRoomTelemetrySample ToSample(Guid sessionId, DateTimeOffset at, double gameTime, double ago = 0)
    {
        var speed = car.Speed;
        // The race may have crossed the line just after this sample.
        var before = car.CompletedLaps > 0 && race.Time - ago < car.LapStartedAt;
        var point = Circuit.Instance.PointAt(NotBeforeTheLine(car.Distance - speed * ago));
        var given = _place.Time <= race.Time - ago + 1e-9 ? _place.Distance : _placeBefore.Distance;
        var place = NotBeforeTheLine(given) / Circuit.Instance.Length;
        place -= Math.Floor(place);
        var gear = _model.GearTops.TakeWhile(top => speed >= top * 0.96).Count() is var found && found < _model.GearTops.Count ? found : _model.GearTops.Count - 1;
        var rpm = Math.Max(1500, speed / _model.GearTops[gear] * _model.MaxRpm);
        var steering = Math.Clamp((_model.WheelBase * point.Curvature + 0.0015 * _side) * 3.2, -1, 1);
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
            LapNumber = car.CompletedLaps + (before ? 0 : 1),
            Sector = before ? 3 : car.Sector,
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
            RideHeightFl = (float)(_model.FrontHeight - _travel[0]), RideHeightFr = (float)(_model.FrontHeight - _travel[1]),
            RideHeightRl = (float)(_model.RearHeight - _travel[2]), RideHeightRr = (float)(_model.RearHeight - _travel[3]),
            CamberFl = CamberOf(0), CamberFr = CamberOf(1), CamberRl = CamberOf(2), CamberRr = CamberOf(3),
            ThirdSpringTravelFront = (float)((_travel[0] + _travel[1]) / 2), ThirdSpringTravelRear = (float)((_travel[2] + _travel[3]) / 2),
            ThirdSpringVelocityFront = (float)((_travelSpeed[0] + _travelSpeed[1]) / 2), ThirdSpringVelocityRear = (float)((_travelSpeed[2] + _travelSpeed[3]) / 2),
            FrontRollAngle = (float)(roll * 0.9), RearRollAngle = (float)(roll * 1.1),
            FrontWingHeight = (float)(_model.FrontHeight + 0.01 - (_travel[0] + _travel[1]) / 2),

            WorldPositionX = point.X, WorldPositionY = point.Y, WorldPositionZ = point.Z,
            LocalVelocityLongitudinal = (float)speed, LocalVelocityLateral = (float)(-_side * 0.02), LocalVelocityVertical = (float)(speed * point.Slope),
            AccelerationLongitudinal = (float)_along, AccelerationLateral = (float)_side, AccelerationVertical = (float)(_travelSpeed[0] * 2),
            GforceLongitudinal = (float)(_along / CarModel.Gravity), GforceLateral = (float)(_side / CarModel.Gravity), GforceVertical = (float)(1 + _travelSpeed[0] * 2 / CarModel.Gravity),
            OrientationPitch = (float)(Math.Atan(point.Slope) + pitch), OrientationYaw = (float)Math.IEEERemainder(point.Heading, 2 * Math.PI), OrientationRoll = (float)roll,
            AngularAccelerationPitch = 0, AngularAccelerationYaw = (float)_yawAcceleration, AngularAccelerationRoll = 0,
            PitchRate = (float)((_travelSpeed[0] - _travelSpeed[2]) / _model.WheelBase), YawRate = (float)_yawRate, RollRate = (float)((_travelSpeed[1] - _travelSpeed[0]) / 1.65),
            DownforceNewtons = (float)_model.Downforce(speed),
            EngineTorqueNewtonMetres = (float)(_throttle * _model.EnginePull(speed) * _model.Mass * speed / (rpm * Math.PI / 30)),
            SteeringForce = (float)(_side * 1.1), SteeringForcePercent = (float)Math.Clamp(Math.Abs(_side) * 4, 0, 100),

            EngineTempCelsius = (float)_engine, EngineOilTempCelsius = (float)_oil,
            EngineOilPressureKpa = (float)(180 + rpm * 0.03), FuelPressureKpa = 58.5f,
            TurboPressureBar = (float)(0.2 + 0.8 * _throttle),
            EngineMapSetting = 2, EngineBrakeSetting = 1,
            // Not reported for a car that has none.
            BatteryStateOfChargePercent = _model.Battery is { } battery ? (float)(_charge / battery * 100) : null,
            VirtualEnergyLeftMj = EnergyIn(_fuel), VirtualEnergyCapacityMj = EnergyIn(_model.Tank), VirtualEnergyPerLapMj = EnergyIn(MostBurntInALap),

            AbsSetting = _model.HasAbs ? (short)4 : null, AbsActive = _model.HasAbs ? _brakePedal > 0.93 && speed > 12 : null,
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
            IncidentPoints = Math.Min(IncidentPointsAllowed, car.Cuts + 3 * car.Spins), MaxIncidentPoints = IncidentPointsAllowed,
            CutTrackWarnings = car.Cuts,
        };

        // The place must belong to the lap.
        double NotBeforeTheLine(double metres) =>
            car.CompletedLaps == 0 ? metres
            : before ? Math.Min(metres, car.CompletedLaps * Circuit.Instance.Length - 0.001)
            : Math.Max(metres, car.CompletedLaps * Circuit.Instance.Length);

        // Metres on the track from another car to this one.
        double Behind(RaceCar other) => (car.Place - other.Place + 1) % 1 * Circuit.Instance.Length;

        float? EnergyIn(double litres) => _model.Battery is null ? null : (float)(litres * JoulesPerLitre / 1_000_000);

        float WheelSpeedOf(int wheel) => (float)(speed * (1 + _slip[wheel]));
        float RotationOf(int wheel) => (float)(speed * (1 + _slip[wheel]) / WheelRadius);
        float PressureOf(int wheel) => (float)(150 * (_tyre[wheel] + 273) / (AirTemperature + 273));
        float GripOf(int wheel) => (float)Math.Clamp(0.985 - _wear[wheel] * 0.6 - _dirt[wheel] * 0.2 - Math.Abs(_tyre[wheel] - 85) * 0.0012, 0, 1);

        // Camber makes the inside warmer, and turning warms the outside of the tyre that carries the car.
        float TreadOf(int wheel, int edge) => (float)(_tyre[wheel] + edge * (2.6 - (wheel % 2 == 0 ? 1 : -1) * _side * 0.18));

        // Radians, and negative when the top leans in.
        float CamberOf(int wheel) => (float)((wheel < 2 ? -0.058 : -0.040) - (wheel % 2 == 0 ? 1 : -1) * roll * 0.8);
    }

    private static OperatingWindow WindowOf(Corner corner, float brakes) => new(corner, 4, 85, 60, 100, brakes, brakes / 2, brakes * 1.5f);

    /// <summary>How much of the way something goes in a step, when it goes this much of it in a sixtieth of a second.</summary>
    private static double Share(double inASixtieth) => 1 - Math.Pow(1 - inASixtieth, Race.Step * 60);

    private static short Flag(bool shown) => shown ? (short)1 : (short)0;
}
