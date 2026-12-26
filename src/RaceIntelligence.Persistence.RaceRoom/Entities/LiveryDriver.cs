namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>That the name of a <see cref="ListedDriver"/> is on a <see cref="Livery"/>.</summary>
public sealed class LiveryDriver
{
    public required string LiveryId { get; set; }

    public int ListedDriverId { get; set; }
}
