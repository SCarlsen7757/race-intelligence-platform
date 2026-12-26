using System.Text.Json;
using Microsoft.Extensions.Options;

namespace RaceIntelligence.Collector;

/// <summary>
/// The file that the admin portal makes for a driver, with the addresses of the server and the driver's key. It is put
/// beside the program, which comes without one, so that a new version never replaces it.
/// </summary>
internal static class SettingsFile
{
    /// <summary>What .NET reads by itself, before environment variables and the command line.</summary>
    public const string Name = "appsettings.json";

    /// <summary>
    /// What to tell the driver about settings that a collector can't start with. Null when something else is wrong.
    /// </summary>
    /// <param name="problem">What went wrong while starting.</param>
    /// <param name="path">Where the file belongs.</param>
    public static string? Explain(Exception problem, string path)
    {
        ArgumentNullException.ThrowIfNull(problem);

        if (problem is InvalidDataException)
        {
            // The message names the file, and the innermost exception says what is wrong with it.
            return problem.Message + Environment.NewLine + (problem.GetBaseException() is JsonException { LineNumber: { } line }
                ? $"The mistake is in line {line + 1}, or just before it."
                : problem.GetBaseException().Message);
        }

        // Each block of settings is checked by itself, and with mistakes in two there is one exception around both.
        var mistakes = ((problem as AggregateException)?.InnerExceptions ?? [problem]).Select(MistakesIn).ToList();
        if (mistakes.Contains(null))
        {
            return null;
        }

        string heading = File.Exists(path)
            ? "Something is missing or wrong in the settings:"
            : $"There is no {Path.GetFileName(path)} in {Path.GetDirectoryName(path)}. "
                + "Whoever runs the server can make it for you. This is missing or wrong without it:";
        return string.Join(Environment.NewLine, [heading, .. mistakes.SelectMany(some => some!).Select(mistake => $"- {mistake}")]);
    }

    private static IEnumerable<string>? MistakesIn(Exception problem) => problem switch
    {
        OptionsValidationException { Failures: var failures } => failures,
        // A value of the wrong kind. The message names the setting.
        InvalidOperationException { Source: "Microsoft.Extensions.Configuration.Binder" } => [problem.Message],
        _ => null,
    };
}
