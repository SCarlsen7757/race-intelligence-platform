namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>One way to drive a <see cref="Track"/>, such as "Grand Prix". From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class TrackLayout
{
    /// <summary>RaceRoom's own number.</summary>
    public int Id { get; set; }

    public int? TrackId { get; set; }

    public Track? Track { get; set; }

    /// <summary>What the game calls it, or the list as long as nobody has driven there.</summary>
    public string? Name { get; set; }

    /// <summary>How many cars there is room for.</summary>
    public int? MaxVehicles { get; set; }
}
