using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Shouldly;

namespace RaceIntelligence.Architecture.Tests;

/// <summary>Patterns of docs/patterns.md that can be seen in the text of the code.</summary>
public sealed class CodePatternTests
{
    private static readonly string Source = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));

    /// <summary>A repository only notes the time, so it may ask the computer itself.</summary>
    [Fact]
    public void Time_comes_from_a_TimeProvider()
    {
        var problems = Code()
            .Where(file => !file.Path.Contains($"{Path.DirectorySeparatorChar}Repositories{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(file => file.Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Where(access => access.Name.Identifier.Text is "Now" or "UtcNow" or "Today"
                    && access.Expression.ToString().Split('.')[^1] is "DateTime" or "DateTimeOffset")
                .Select(access => file.At(access)));

        problems.ShouldBeEmpty();
    }

    /// <summary>With only a duration, a wait uses the computer's clock, and a test has to sit it out.</summary>
    /// <remarks>Not for the few limits on closing a connection or stopping, which are about the real time.</remarks>
    [Fact]
    public void Waiting_uses_a_TimeProvider()
    {
        var problems = Code().SelectMany(file => file.Root.DescendantNodes()
            .Where(node => node switch
            {
                InvocationExpressionSyntax call => call.Expression.ToString().EndsWith("Task.Delay", StringComparison.Ordinal)
                    && !HasClock(call.ArgumentList),
                ObjectCreationExpressionSyntax made => made.Type.ToString() == "PeriodicTimer" && !HasClock(made.ArgumentList),
                _ => false,
            })
            .Select(node => file.At(node)));

        problems.ShouldBeEmpty();

        // It comes after the duration, and is known by its name, as this only sees the text.
        static bool HasClock(ArgumentListSyntax? arguments) => arguments?.Arguments.Skip(1).Any(argument =>
            argument.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax
            && (argument.ToString().Contains("clock", StringComparison.OrdinalIgnoreCase)
                || argument.ToString().Contains("timeProvider", StringComparison.OrdinalIgnoreCase))) ?? false;
    }

    /// <summary>
    /// The keeper can be in another program than the connections. A call from one to the other would work in every test with
    /// one hub, and only there.
    /// </summary>
    [Fact]
    public void The_two_halves_of_the_live_hub_only_meet_on_the_bus()
    {
        string[] keeper = ["LiveRoomRegistry", "LiveRoom", "LiveKeeper", "LiveRoomJanitor", "KeeperLink"];
        string[] connections = ["LiveViewerRegistry", "LiveViewer", "LiveRoomCopies", "LiveCollectors", "HubLink"];
        var hub = Code().Where(file => file.Path.Contains($"{Path.DirectorySeparatorChar}RaceIntelligence.Web{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).ToList();

        In("Rooms").ShouldNotBeEmpty();
        In("Rooms").SelectMany(file => Uses(file, connections)).ShouldBeEmpty();
        In("Features", "Viewers", "Publishers").SelectMany(file => Uses(file, keeper)).ShouldBeEmpty();

        IEnumerable<CodeFile> In(params string[] folders) =>
            hub.Where(file => file.Path.Split(Path.DirectorySeparatorChar).Intersect(folders).Any());

        static IEnumerable<string> Uses(CodeFile file, string[] names) => file.Root.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(name => names.Contains(name.Identifier.Text)).Select(file.At);
    }

    [Fact]
    public void Our_own_settings_are_checked_at_the_start()
    {
        var ours = Code()
            .SelectMany(file => file.Root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            .Select(type => type.Identifier.Text)
            .Where(name => name.EndsWith("Options", StringComparison.Ordinal))
            .ToHashSet();

        var added = Code()
            .SelectMany(file => file.Root.DescendantNodes().OfType<GenericNameSyntax>()
                .Where(IsAdded)
                .Select(name => (Place: file.At(name), Checked: CalledAfter(name).Contains("ValidateOnStart"))))
            .ToList();

        added.ShouldNotBeEmpty();
        added.Where(options => !options.Checked).Select(options => options.Place).ShouldBeEmpty();

        bool IsAdded(GenericNameSyntax name) =>
            name.Identifier.Text is "AddOptions" or "Configure" && ours.Contains(name.TypeArgumentList.Arguments[0].ToString());

        // The methods that are called on the result, one after another, until the next settings are added.
        IEnumerable<string> CalledAfter(GenericNameSyntax added) =>
            added.Ancestors()
                .TakeWhile(parent => parent is MemberAccessExpressionSyntax or InvocationExpressionSyntax)
                .OfType<MemberAccessExpressionSyntax>()
                .Select(access => access.Name)
                .TakeWhile(name => name == added || name is not GenericNameSyntax generic || !IsAdded(generic))
                .Select(name => name.Identifier.Text);
    }

    private static IEnumerable<CodeFile> Code() =>
        from path in Directory.EnumerateFiles(Source, "*.cs", SearchOption.AllDirectories)
        let parts = Path.GetRelativePath(Source, path).Split(Path.DirectorySeparatorChar)
        where !parts.Contains("bin") && !parts.Contains("obj") && !parts.Contains("Migrations")
        select new CodeFile(path, CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot());

    private sealed record CodeFile(string Path, SyntaxNode Root)
    {
        public string At(SyntaxNode node) => $"{Path}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1} {node}";
    }
}
