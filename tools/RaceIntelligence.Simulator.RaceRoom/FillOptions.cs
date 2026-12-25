using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>The sessions to fill a database with, each weekend on another track unless one is chosen. Nothing here depends on today, so that the same command gives the same ones.</summary>
internal sealed record FillOptions : SimulationOptions
{
    public FillOptions()
    {
        Minutes = 20;
        Session = SessionChoice.Weekend;
        Seed = 1;
        Start = new DateTimeOffset(2026, 1, 3, 18, 0, 0, TimeSpan.Zero);
    }

    /// <summary>One a week, from <see cref="SimulationOptions.Start"/> on.</summary>
    [Range(1, 200)]
    public int Weekends { get; init; } = 3;

    /// <summary>How many of the cars send their telemetry.</summary>
    [Range(1, RaceRoom.Field.MostCars)]
    public int Drivers { get; init; } = 3;

    /// <summary>Their slots: the chosen car, and others spread over the field.</summary>
    public IReadOnlyList<int> Slots
    {
        get
        {
            var cars = Field.Count;
            return [.. Enumerable.Range(0, Drivers).Select(number => (Driver + number * cars / Drivers) % cars)];
        }
    }

    /// <summary>Whoever sends their telemetry is a player.</summary>
    public override IReadOnlySet<int> Computers => base.Computers.Except(Slots).ToHashSet();

    /// <summary>One of those who send their telemetry has another name in the first half of them.</summary>
    public override SimulationOptions Number(int number) =>
        base.Number(number) with { EarlierNameOf = number < Weekends / 2 ? Slots[^1] : null };

    public override IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var failures = base.Validate(validationContext).ToList();
        if (failures.Count == 0 && Drivers > Field.Count)
        {
            failures.Add(new ValidationResult($"--drivers: there are only {Field.Count} cars in the race.", [nameof(Drivers)]));
        }

        return failures;
    }

    public static new FillOptions From(string[] args)
    {
        // Without a date it would be today, and tomorrow the same command would make other sessions.
        if (new ConfigurationBuilder().AddCommandLine(args).Build()[nameof(Start)] is { } start
            && DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var parsed)
            && parsed.Year == 1)
        {
            throw new ValidationException("--start needs a date, such as 2026-01-03T18:00:00Z.");
        }

        return From<FillOptions>(args);
    }
}
