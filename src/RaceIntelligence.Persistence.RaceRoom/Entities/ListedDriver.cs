namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>
/// Somebody whose name RaceRoom puts on a <see cref="Livery"/>. Not a <see cref="Driver"/>, who was in a session: the ids of
/// the two have nothing to do with each other.
/// </summary>
public sealed class ListedDriver
{
    /// <summary>RaceRoom's own number.</summary>
    public int Id { get; set; }

    public required string Forename { get; set; }

    public required string Surname { get; set; }
}
