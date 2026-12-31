using System.Text.Json;
using System.Text.RegularExpressions;

namespace RaceIntelligence.Dashboard.TestSupport;

/// <summary>
/// The TypeScript types that the web pages have for what the servers send.
/// </summary>
/// <remarks>
/// They are written by hand, and nothing but a test connects them with the C# types. A renamed field compiles on
/// both sides and shows up as an empty column.
/// </remarks>
public sealed partial class DashboardTypes
{
    private DashboardTypes(string text) => Text = text;

    /// <summary>The whole file.</summary>
    public string Text { get; }

    /// <summary>Reads a file below <c>web/</c>, from the sources and not from a copy that could be old.</summary>
    public static DashboardTypes In(string pathInWeb) => new(TextOf(pathInWeb));

    /// <summary>The text of a file below <c>web/</c>.</summary>
    public static string TextOf(string pathInWeb) => File.ReadAllText(PathOf(pathInWeb)).ReplaceLineEndings("\n");

    /// <summary>Where a file below <c>web/</c> is in the repository.</summary>
    public static string PathOf(string pathInWeb)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "RaceIntelligence.slnx")))
        {
            folder = folder.Parent ?? throw new DirectoryNotFoundException("The tests don't run inside the repository.");
        }

        return Path.Combine(folder.FullName, "web", pathInWeb);
    }

    /// <summary>The names of the fields of an interface, with a <c>?</c> after one that may be left out.</summary>
    public IReadOnlyList<string> FieldsOf(string name) => [.. Field.Matches(BodyOf(name)).Select(match => match.Groups[1].Value)];

    /// <summary>What an interface has as its <c>type</c>, by which messages are told apart.</summary>
    public string KindOf(string name) => Kind.Match(BodyOf(name)).Groups[1].Value;

    /// <summary>The values of a type that is one of several texts.</summary>
    public IReadOnlyList<string> ValuesOf(string name) =>
        [.. Value.Matches(Between($"export type {name} =", ";")).Select(match => match.Groups[1].Value)];

    /// <summary>
    /// The names that a C# type has in JSON, with a <c>?</c> after one that can be null, as those are left out.
    /// </summary>
    public static IReadOnlyList<string> FieldsInJson(Type type, JsonSerializerOptions options)
    {
        options = new(options);
        options.MakeReadOnly(populateMissingResolver: true);
        return [.. options.GetTypeInfo(type).Properties.Select(property => property.Name + (property.IsGetNullable ? "?" : ""))];
    }

    private string BodyOf(string name) => Between($"export interface {name} {{", "\n}");

    private string Between(string start, string end)
    {
        var from = Text.IndexOf(start, StringComparison.Ordinal);
        return from < 0
            ? throw new InvalidOperationException($"The web pages have no '{start}'.")
            : Text[(from + start.Length)..Text.IndexOf(end, from, StringComparison.Ordinal)];
    }

    [GeneratedRegex(@"^\s{2}(?:readonly )?(\w+\??):", RegexOptions.Multiline)]
    private static partial Regex Field { get; }

    [GeneratedRegex(@"^\s{2}type: '(\w+)';", RegexOptions.Multiline)]
    private static partial Regex Kind { get; }

    [GeneratedRegex(@"'(\w+)'")]
    private static partial Regex Value { get; }
}
