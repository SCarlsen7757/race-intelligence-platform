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
                .Where(access => access.ToString() is
                    "DateTime.Now" or "DateTime.UtcNow" or "DateTime.Today" or "DateTimeOffset.Now" or "DateTimeOffset.UtcNow")
                .Select(access => file.At(access)));

        problems.ShouldBeEmpty();
    }

    /// <summary>With only a duration, a wait uses the computer's clock, and a test has to sit it out.</summary>
    [Fact]
    public void Waiting_uses_a_TimeProvider()
    {
        var problems = Code().SelectMany(file => file.Root.DescendantNodes()
            .Where(node => node switch
            {
                InvocationExpressionSyntax call => call.Expression.ToString() == "Task.Delay" && call.ArgumentList.Arguments.Count < 3,
                ObjectCreationExpressionSyntax made => made.Type.ToString() == "PeriodicTimer" && made.ArgumentList?.Arguments.Count < 2,
                _ => false,
            })
            .Select(node => file.At(node)));

        problems.ShouldBeEmpty();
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
                .Where(name => name.Identifier.Text == "AddOptions" && ours.Contains(name.TypeArgumentList.Arguments[0].ToString()))
                .Select(name => (Place: file.At(name), Statement: name.FirstAncestorOrSelf<StatementSyntax>()!.ToString())))
            .ToList();

        added.ShouldNotBeEmpty();
        added.Where(options => !options.Statement.Contains(".ValidateOnStart()", StringComparison.Ordinal))
            .Select(options => options.Place)
            .ShouldBeEmpty();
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
