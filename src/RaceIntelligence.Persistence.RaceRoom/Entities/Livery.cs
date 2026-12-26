namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>How a car is painted. From RaceRoom's list, see <see cref="ContentList"/>.</summary>
public sealed class Livery
{
    /// <summary>RaceRoom's own number. See <see cref="Car.Id"/> for why it is text here.</summary>
    public required string Id { get; set; }

    /// <summary>Mostly the start number, such as "#12". Null until a list has it.</summary>
    public string? Name { get; set; }

    public string? CarId { get; set; }

    public int? TeamId { get; set; }

    /// <summary>What is written on the car, which can be another name than that of its <see cref="Team"/>.</summary>
    public string? TeamName { get; set; }
}
