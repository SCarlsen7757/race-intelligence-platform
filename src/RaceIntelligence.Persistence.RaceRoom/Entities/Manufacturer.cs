namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>Who makes a car. From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class Manufacturer
{
    /// <summary>RaceRoom's own number.</summary>
    public int Id { get; set; }

    /// <summary>Null until a list has it.</summary>
    public string? Name { get; set; }
}
