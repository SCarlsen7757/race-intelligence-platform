namespace RaceIntelligence.Simulator.RaceRoom.Tests;

internal static class Races
{
    public static IReadOnlyList<FieldCar> Usual { get; } = FieldOf(Field.Usual);

    public static IReadOnlyList<FieldCar> FieldOf(string text) =>
        Field.TryParse(text, out var cars, out var error) ? cars : throw new InvalidOperationException(error);

    /// <summary>To the end, or until long after it should have ended.</summary>
    public static Race Drive(Race race)
    {
        while (!race.Over && race.Time < race.Seconds + 600)
        {
            race.Advance();
        }

        return race;
    }
}
