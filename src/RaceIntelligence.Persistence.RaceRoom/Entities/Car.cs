namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>A model of a car. From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class Car
{
    /// <summary>
    /// RaceRoom's own number. Text here and a number in the table, because it is text in
    /// <see cref="RaceIntelligence.Core.Storage.SessionEntry"/>, which points at it.
    /// </summary>
    public required string Id { get; set; }

    /// <summary>Null until a list has it.</summary>
    public string? Name { get; set; }

    /// <summary>What it is sold as, which can be another name than that of its <see cref="Manufacturer"/>.</summary>
    public string? Brand { get; set; }

    public int? CarClassId { get; set; }

    public int? ManufacturerId { get; set; }

    /// <summary>The livery that it is shown in when none is chosen.</summary>
    public string? DefaultLiveryId { get; set; }
}
