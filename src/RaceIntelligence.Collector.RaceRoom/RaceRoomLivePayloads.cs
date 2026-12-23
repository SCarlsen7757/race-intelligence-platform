using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Collector.RaceRoom;

// What the RaceRoom frontend receives as the payload of a car frame. The hub never reads any of it,
// so these names are an agreement between this project and the frontend only. A value the simulator
// did not report is null, which JSON omits; it is never sent as zero.

/// <summary>What a driver is doing right now, sent on every poll.</summary>
/// <param name="SimulationTime">Seconds on the simulator's own clock, which stops when the game pauses.</param>
/// <param name="LapNumber">The lap in progress.</param>
/// <param name="Sector">Current sector.</param>
/// <param name="TrackPositionFraction">Progress around the lap, 0..1.</param>
/// <param name="SpeedMetersPerSecond">Speed.</param>
/// <param name="Throttle">Pedal position, 0..1.</param>
/// <param name="Brake">Pedal position, 0..1.</param>
/// <param name="Clutch">Pedal position, 0..1.</param>
/// <param name="Steering">Wheel position, -1..1.</param>
/// <param name="Gear">-1 is reverse, 0 is neutral.</param>
/// <param name="EngineRpm">Engine speed.</param>
/// <param name="FuelLeftLiters">Fuel in the tank.</param>
/// <param name="BrakePressureKiloNewtons">
/// Per corner, in wheel order. Here rather than among the slower values because it rises and falls
/// within one braking event, and is read against the pedal that caused it.
/// </param>
/// <param name="AbsSetting">The setting on the dial.</param>
/// <param name="AbsActive">Whether ABS is intervening.</param>
/// <param name="TractionControlSetting">The setting on the dial.</param>
/// <param name="TractionControlActive">Whether traction control is intervening.</param>
/// <param name="BrakeBias">Share of braking on the front axle, 0..1.</param>
public sealed record RaceRoomFastPayload(
    double SimulationTime,
    int LapNumber,
    int Sector,
    float? TrackPositionFraction,
    float SpeedMetersPerSecond,
    float? Throttle,
    float? Brake,
    float? Clutch,
    float Steering,
    int? Gear,
    float EngineRpm,
    float FuelLeftLiters,
    IReadOnlyList<float?> BrakePressureKiloNewtons,
    int? AbsSetting,
    bool? AbsActive,
    int? TractionControlSetting,
    bool? TractionControlActive,
    float? BrakeBias);

/// <summary>The tyres, which are read over a stint. Every list is in wheel order: FL, FR, RL, RR.</summary>
/// <param name="TyrePressureKpa">Per corner.</param>
/// <param name="TyreWear">Per corner, 0..1.</param>
/// <param name="TyreTemperatureCelsius">Per corner, across the tread.</param>
public sealed record RaceRoomMediumPayload(
    IReadOnlyList<float?> TyrePressureKpa,
    IReadOnlyList<float?> TyreWear,
    IReadOnlyList<TreadTemperatures> TyreTemperatureCelsius);

/// <summary>
/// One tyre's temperatures. Three readings, because inner against outer is what shows a camber or
/// pressure that is wrong.
/// </summary>
/// <param name="Inner">Inner shoulder.</param>
/// <param name="Middle">Middle of the tread.</param>
/// <param name="Outer">Outer shoulder.</param>
public sealed record TreadTemperatures(float? Inner, float? Middle, float? Outer);

/// <summary>Everything else, whole: damage, flags, penalties, engine health.</summary>
/// <remarks>
/// The whole sample rather than a chosen few channels. Once a second it costs little, and a channel
/// left off by mistake would only show up as a panel that never fills.
/// </remarks>
/// <param name="Sample">The sample as read.</param>
/// <param name="OperatingWindows">The tyre and brake temperature bands in force, one per corner.</param>
/// <param name="Clock">What is left of a session that ends on the clock.</param>
public sealed record RaceRoomSlowPayload(
    RaceRoomTelemetrySample Sample,
    IReadOnlyList<OperatingWindow> OperatingWindows,
    SessionClock? Clock);
