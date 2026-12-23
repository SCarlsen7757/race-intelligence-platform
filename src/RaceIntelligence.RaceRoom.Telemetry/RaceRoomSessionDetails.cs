namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>What RaceRoom reports about a session beyond what every simulator does.</summary>
/// <remarks>
/// RaceRoom's own raw values, including <c>-1</c> for "not available". Its codes are translated by
/// whatever analyses them, not here.
/// </remarks>
public sealed record RaceRoomSessionDetails
{
    /// <summary><c>-1</c> not available, <c>0</c> off, <c>1</c> to <c>4</c> for 1x to 4x. Independent of <see cref="TyreWearRate"/>.</summary>
    /// <remarks>Sessions run at different rates are not comparable inputs to a fuel or tyre model.</remarks>
    public int? FuelUsageRate { get; init; }

    /// <summary>The same codes as <see cref="FuelUsageRate"/>.</summary>
    public int? TyreWearRate { get; init; }

    public int? GameMode { get; init; }

    public int? SessionIteration { get; init; }

    public int? SessionLengthFormat { get; init; }

    public int? NumberOfLaps { get; init; }

    public float? SessionTimeDurationSeconds { get; init; }

    public int? PitWindowStart { get; init; }

    public int? PitWindowEnd { get; init; }

    public int? MaxIncidentPoints { get; init; }

    public int? ControlType { get; init; }

    public RaceRoomVehicleDetails? Vehicle { get; init; }
}

public sealed record RaceRoomVehicleDetails
{
    public int? CarNumber { get; init; }

    public int? ClassId { get; init; }

    public int? ModelId { get; init; }

    public int? UserId { get; init; }

    public int? SlotId { get; init; }

    public int? TeamId { get; init; }

    public int? LiveryId { get; init; }

    public int? ManufacturerId { get; init; }

    public int? EngineType { get; init; }
}

/// <summary>What RaceRoom reports about a lap beyond what every simulator does.</summary>
/// <param name="FuelUsed">
/// Litres. RaceRoom's estimate of the fuel a lap takes, later the most any lap has taken. It is not
/// a measurement of this lap.
/// </param>
public sealed record RaceRoomLapDetails(float? FuelUsed);
