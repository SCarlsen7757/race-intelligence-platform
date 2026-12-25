using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <param name="Slot">Counted through all classes.</param>
/// <param name="Number">Counted from 1 in its class.</param>
internal sealed record FieldCar(int Slot, CarClass Class, int Number, CarModel Model)
{
    /// <summary>The game drives it, unless somebody is chosen to record there.</summary>
    public bool IsComputer => Slot % 10 == 9;
}

/// <summary>Which cars are in the race: class after class, and in a class each type in turn.</summary>
internal static class Field
{
    public const string Usual = "Hypercar=8,LMP2=8,LMGT3=14";
    public const int MostCars = 60;

    /// <param name="text">Such as <c>Hypercar=8,LMGT3=20</c>.</param>
    public static bool TryParse(string text, [NotNullWhen(true)] out IReadOnlyList<FieldCar>? cars, [NotNullWhen(false)] out string? error)
    {
        cars = null;
        var counts = new Dictionary<CarClass, int>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var (name, count) = part.Split('=', StringSplitOptions.TrimEntries) is [var before, var after] ? (before, after) : (part, "");
            if (CarClass.All.FirstOrDefault(one => Same(one.Name, name)) is not { } carClass)
            {
                error = $"There is no class '{name}'. There are {string.Join(", ", CarClass.All.Select(one => one.Name))}.";
                return false;
            }

            if (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || !counts.TryAdd(carClass, amount))
            {
                error = $"Give each class once with its number of cars, such as '{Usual}'. This is not right: '{part}'.";
                return false;
            }
        }

        if (counts.Values.Sum(count => (long)count) is < 1 or > MostCars)
        {
            error = $"There can be 1 to {MostCars} cars.";
            return false;
        }

        var slot = 0;
        cars =
        [
            .. CarClass.All.SelectMany(carClass => Enumerable.Range(0, counts.GetValueOrDefault(carClass))
                .Select(i => new FieldCar(slot++, carClass, i + 1, carClass.Models[i % carClass.Models.Count]))),
        ];
        error = null;
        return true;
    }

    /// <param name="text"><c>LMP2</c> for the first car of a class, <c>LMP2:3</c> for the third, or the name of a car.
    /// Null is the car in the middle, or the one before it if the game drives that.</param>
    public static FieldCar? Find(IReadOnlyList<FieldCar> cars, string? text)
    {
        if (text is null)
        {
            return cars[cars.Count / 2] is { IsComputer: true } middle ? cars[middle.Slot - 1] : cars[cars.Count / 2];
        }

        var (name, number) = text.Split(':', StringSplitOptions.TrimEntries) is [var before, var after] ? (before, after) : (text.Trim(), null);
        var fitting = cars.Where(car => Same(car.Class.Name, name) || Same(car.Model.Name, name)).ToList();
        return number is null ? fitting.FirstOrDefault()
            : int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var nth) && nth >= 1 ? fitting.ElementAtOrDefault(nth - 1)
            : null;
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
