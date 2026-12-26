using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RaceIntelligence.Persistence.RaceRoom.Converters;

/// <summary>RaceRoom's ids are numbers, and text in shared code, because another simulator can have something else.</summary>
public sealed class SimIdConverter() : ValueConverter<string, int>(
    id => int.Parse(id, NumberStyles.None, CultureInfo.InvariantCulture),
    number => number.ToString(CultureInfo.InvariantCulture))
{
    /// <summary>The number of an id, or null when it is none that RaceRoom can have.</summary>
    public static int? Parse(string? id) =>
        int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
}
