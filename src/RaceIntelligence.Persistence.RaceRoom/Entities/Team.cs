namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>A racing team. From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class Team
{
    /// <summary>RaceRoom's own number.</summary>
    public int Id { get; set; }

    public required string Name { get; set; }

    /// <summary>RaceRoom's own word for what kind of team it is.</summary>
    public string? Type { get; set; }
}
