using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Options;

namespace RaceIntelligence.Collector;

/// <summary>
/// The file that the admin portal makes for a driver, with the addresses of the server and the driver's key. It is put
/// beside the program.
/// </summary>
internal static class SettingsFile
{
    /// <summary>
    /// Adds the file after the program's own settings and before environment variables and the command line, so that it
    /// is stronger than the first and weaker than the others.
    /// </summary>
    public static void Add(IConfigurationBuilder configuration, string name)
    {
        var sources = configuration.Sources;
        var last = sources.Select((source, index) => source is JsonConfigurationSource ? index : -1).Max();
        sources.Insert(last + 1, new JsonConfigurationSource { Path = name, Optional = true });
    }

    /// <summary>
    /// What to tell the driver about settings that a collector can't start with. Null when something else is wrong.
    /// </summary>
    /// <param name="problem">What went wrong while starting.</param>
    /// <param name="path">Where the file belongs, or null for a program without one.</param>
    public static string? Explain(Exception problem, string? path)
    {
        ArgumentNullException.ThrowIfNull(problem);

        if (problem is InvalidDataException && problem.GetBaseException() is JsonException { LineNumber: { } line })
        {
            return $"{problem.Message}{Environment.NewLine}The mistake is in line {line + 1}, or just before it.";
        }

        // Each block of settings is checked by itself, and with mistakes in two there is one exception around both.
        var mistakes = ((problem as AggregateException)?.InnerExceptions ?? [problem]).Select(MistakesIn).ToList();
        if (mistakes.Contains(null))
        {
            return null;
        }

        string heading = path is null || File.Exists(path)
            ? "Something is missing or wrong in the settings:"
            : $"There is no {Path.GetFileName(path)} in {Path.GetDirectoryName(path)}. "
                + "Whoever runs the server can make it for you. Without it, this is missing:";
        return string.Join(Environment.NewLine, [heading, .. mistakes.SelectMany(some => some!).Select(mistake => $"- {mistake}")]);
    }

    private static IEnumerable<string>? MistakesIn(Exception problem) => problem switch
    {
        OptionsValidationException { Failures: var failures } => failures,
        // A value of the wrong kind. The message names the setting.
        InvalidOperationException when problem.GetBaseException() is FormatException => [problem.Message],
        _ => null,
    };
}
