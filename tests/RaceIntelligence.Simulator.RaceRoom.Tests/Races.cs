namespace RaceIntelligence.Simulator.RaceRoom.Tests;

internal static class Races
{
    public static IReadOnlyList<FieldCar> Usual { get; } = FieldOf(Field.Usual);

    public static IReadOnlyList<FieldCar> FieldOf(string text) =>
        Field.TryParse(text, out var cars, out var error) ? cars : throw new InvalidOperationException(error);

    /// <summary>The seconds of a perfect lap by every type of car, from the fastest classes to the slowest.</summary>
    public static IReadOnlyList<IReadOnlyList<double>> LapsByLevel(Circuit circuit) =>
    [
        .. CarClass.All.GroupBy(one => one.Level).Select(equals =>
            (IReadOnlyList<double>)[.. equals.SelectMany(one => one.Models).Select(model => circuit.IdealLapOf(model).Seconds)]),
    ];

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
