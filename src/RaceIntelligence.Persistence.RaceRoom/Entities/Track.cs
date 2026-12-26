namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>A track. From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class Track
{
    /// <summary>RaceRoom's own number.</summary>
    public int Id { get; set; }

    /// <summary>What the game calls it, or the list as long as nobody has driven there.</summary>
    public string? Name { get; set; }
}
