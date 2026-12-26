using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>
/// One session on a game server, whoever recorded it: everything that is the same for all who drove in it.
/// </summary>
/// <remarks>What one driver's collector adds to it is a <see cref="Recording"/>. See ADR 0005.</remarks>
public sealed class Session
{
    /// <summary>Primary key. The id of its first recording, which is the one with the lowest.</summary>
    public Guid Id { get; set; }

    /// <summary>RaceRoom's number of the layout, if known. Sessions without can't be joined or compared.</summary>
    public int? TrackLayoutId { get; set; }

    public TrackLayout? TrackLayout { get; set; }

    /// <summary>
    /// The length of the layout when it was driven, in meters, if the simulator reported one. It is not on the layout,
    /// because an update of the simulator can change it.
    /// </summary>
    public double? LayoutLengthMeters { get; set; }

    /// <summary>RaceRoom's own number for the type, not one of the names in this enum.</summary>
    public SessionType SessionType { get; set; }

    /// <summary>Whether it is the first of its type on this server, the second and so on, if known.</summary>
    public int? Iteration { get; set; }

    /// <summary>RaceRoom's code for how fast fuel is used. -1 is "not available".</summary>
    public int? FuelUsageRate { get; set; }

    /// <summary>RaceRoom's code for how fast the tyres wear. -1 is "not available".</summary>
    public int? TyreWearRate { get; set; }

    /// <summary>RaceRoom's code for the game mode, such as a normal race or a time trial.</summary>
    public int? GameMode { get; set; }

    /// <summary>What ends the session. 0 is the time, 1 the laps, and 2 the time and then one more lap.</summary>
    public int? LengthFormat { get; set; }

    /// <summary>-1 when the laps don't end it.</summary>
    public int? NumberOfLaps { get; set; }

    /// <summary>-1 when the time doesn't end it.</summary>
    public float? DurationSeconds { get; set; }

    /// <summary>In minutes or laps, as the session is counted. -1 when nobody has to stop.</summary>
    public int? PitWindowStart { get; set; }

    /// <summary>As <see cref="PitWindowStart"/>.</summary>
    public int? PitWindowEnd { get; set; }

    /// <summary>A driver with this many is disqualified.</summary>
    public int? MaxIncidentPoints { get; set; }

    /// <summary>When the first recording of it began.</summary>
    public DateTimeOffset StartedAt { get; set; }

    public ICollection<Recording> Recordings { get; set; } = [];
}
