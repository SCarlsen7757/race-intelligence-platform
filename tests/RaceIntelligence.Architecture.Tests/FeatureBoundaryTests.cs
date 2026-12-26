using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Shouldly;

namespace RaceIntelligence.Architecture.Tests;

public sealed class FeatureBoundaryTests
{
    private static readonly string Source = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));

    // Only the composition roots wire independent features together.
    private static readonly Dictionary<string, string> Registrations = new()
    {
        ["RaceIntelligence.Ingest.Api"] = "IngestFeatures.cs",
        ["RaceIntelligence.Read.Api"] = "ReadFeatures.cs",
        ["RaceIntelligence.Read.RaceRoom"] = "RaceRoomReadFeatures.cs",
        ["RaceIntelligence.Identity.Api"] = "IdentityFeatures.cs",
        ["RaceIntelligence.Replay.RaceRoom"] = "ReplayFeatures.cs",
        ["RaceIntelligence.Web"] = "LiveHubRegistration.cs",
    };

    // Tested together with another project, which starts it.
    private static readonly Dictionary<string, string> TestedBy = new()
    {
        ["RaceIntelligence.Read.RaceRoom"] = "RaceIntelligence.Read.Api.Tests",
        ["RaceIntelligence.Identity.Api"] = "RaceIntelligence.Identity.Tests",
    };

    [Fact]
    public void Backend_routes_and_feature_imports_belong_to_their_own_use_case()
    {
        var problems = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(Source, "RaceIntelligence.*"))
        {
            var assembly = Path.GetFileName(directory);
            if (!File.Exists(Path.Combine(directory, $"{assembly}.csproj")))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                var path = Path.GetRelativePath(directory, file);
                var parts = path.Split(Path.DirectorySeparatorChar);
                if (parts[0] is "bin" or "obj" or "Migrations")
                {
                    continue;
                }

                var root = Parse(file);
                var feature = parts is ["Features", var name, _, ..] ? name : null;
                if (feature is not null)
                {
                    var expected = assembly + "." + string.Join('.', parts[..^1]);
                    if (root.Members.OfType<BaseNamespaceDeclarationSyntax>().SingleOrDefault()?.Name.ToString() != expected)
                    {
                        problems.Add($"{file} should declare namespace {expected}");
                    }
                }

                var registration = Registrations.GetValueOrDefault(assembly) == path;
                foreach (var import in FeatureImports(root))
                {
                    var owner = import.Assembly ?? assembly;
                    if (owner != assembly || (!registration && (feature is null || import.Name != feature)))
                    {
                        problems.Add($"{file} imports {owner}.Features.{import.Name}. Share a contract instead.");
                    }
                }

                if (RegistersRoute(root) && (feature is null || parts[^1] != $"{feature}Endpoint.cs"))
                {
                    problems.Add($"{file} registers a route outside its feature endpoint.");
                }
            }
        }

        problems.ShouldBeEmpty();
    }

    [Fact]
    public void Each_endpoint_has_one_registration_and_a_matching_test_folder()
    {
        foreach (var (assembly, registration) in Registrations)
        {
            var project = Path.Combine(Source, assembly);
            var calls = Calls(Parse(Path.Combine(project, registration))).ToList();
            var tests = Path.Combine(TestedBy.GetValueOrDefault(assembly, assembly + ".Tests"), "Features");
            var endpoints = Directory.GetFiles(Path.Combine(project, "Features"), "*Endpoint.cs", SearchOption.AllDirectories);
            endpoints.ShouldNotBeEmpty();
            foreach (var endpoint in endpoints)
            {
                var feature = Directory.GetParent(endpoint)!.Name;
                RegistersRoute(Parse(endpoint)).ShouldBeTrue(endpoint);
                calls.Count(name => name == "Map" + feature).ShouldBe(1, endpoint);

                var folder = Path.Combine(Source, "..", "tests", tests, feature);
                Directory.GetFiles(folder, "*Tests.cs", SearchOption.AllDirectories).ShouldNotBeEmpty();
            }
        }
    }

    private static CompilationUnitSyntax Parse(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        return CSharpSyntaxTree.ParseText(File.ReadAllText(path), cancellationToken: ct).GetCompilationUnitRoot(ct);
    }

    private static IEnumerable<(string? Assembly, string Name)> FeatureImports(CompilationUnitSyntax root)
    {
        foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var import = directive.Name?.ToString().Replace("global::", "") ?? "";
            var parts = import.Split('.');
            var index = Array.IndexOf(parts, "Features");
            if (index >= 0 && index + 1 < parts.Length && (index == 0 || parts[0] == "RaceIntelligence"))
            {
                yield return (index == 0 ? null : string.Join('.', parts[..index]), parts[index + 1]);
            }
        }
    }

    private static IEnumerable<string> Calls(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => call.Expression)
            .OfType<MemberAccessExpressionSyntax>()
            .Select(member => member.Name.Identifier.ValueText);

    private static bool RegistersRoute(CompilationUnitSyntax root) =>
        Calls(root).Any(name => name is "MapGet" or "MapPost" or "MapPatch" or "MapDelete" or "MapPut" or "MapMethods") ||
        root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
            call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Map" } &&
            call.ArgumentList.Arguments is [{ Expression: LiteralExpressionSyntax }, _, ..]);

    /// <summary>
    /// A simulator owns its whole database, so shared code reaches one only through the interfaces in Core.Storage
    /// (ADR 0008). The identity service is not shared by the simulators' storage: it has a database of its own.
    /// </summary>
    [Fact]
    public void Shared_projects_know_no_database()
    {
        var offenders = SharedProjects()
            .Where(project => !project.StartsWith("RaceIntelligence.Identity", StringComparison.Ordinal))
            .Where(project => ReferencesOf(project).Append(project).SelectMany(PackagesOf).Any(package =>
                package.Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) || package.StartsWith("Npgsql", StringComparison.OrdinalIgnoreCase)));

        offenders.ShouldBeEmpty();
    }

    /// <summary>
    /// A project that serves every simulator may not reach one of them, not even through another
    /// project. Otherwise that simulator's telemetry turns into something every other one has to fake.
    /// </summary>
    [Fact]
    public void Only_a_simulators_own_projects_reference_it()
    {
        var offenders = SharedProjects()
            .Where(project => ReferencesOf(project).Any(reference => reference.Contains("RaceRoom", StringComparison.Ordinal)));

        offenders.ShouldBeEmpty();
    }

    private static IEnumerable<string> SharedProjects() => Directory.EnumerateDirectories(Source, "RaceIntelligence.*")
        .Select(directory => Path.GetFileName(directory))
        .Where(project => File.Exists(ProjectFile(project)))
        // AppHost starts every simulator's services, so it is the one shared project that names them.
        .Where(project => !project.Contains("RaceRoom", StringComparison.Ordinal) && project != "RaceIntelligence.AppHost");

    private static IEnumerable<string> PackagesOf(string project) => XDocument.Load(ProjectFile(project))
        .Descendants("PackageReference")
        .Select(package => (string)package.Attribute("Include")!);

    /// <summary>Everything a project references, directly or through another project.</summary>
    private static HashSet<string> ReferencesOf(string project)
    {
        HashSet<string> found = [];
        Queue<string> unread = new([project]);
        while (unread.TryDequeue(out var next))
        {
            foreach (var reference in XDocument.Load(ProjectFile(next)).Descendants("ProjectReference"))
            {
                var name = Path.GetFileNameWithoutExtension(((string)reference.Attribute("Include")!).Replace('\\', '/'));
                if (found.Add(name))
                {
                    unread.Enqueue(name);
                }
            }
        }

        return found;
    }

    private static string ProjectFile(string project) => Path.Combine(Source, project, $"{project}.csproj");
}
