namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>A class of cars. From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class CarClass
{
    /// <summary>RaceRoom's own number.</summary>
    public int Id { get; set; }

    /// <summary>Null until a list has it.</summary>
    public string? Name { get; set; }

    /// <summary>RaceRoom's own measure of how fast the class is. A lower number is faster.</summary>
    public int? PerformanceIndex { get; set; }
}
