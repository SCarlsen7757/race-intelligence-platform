using System.Text.Json;
using System.Text.RegularExpressions;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Features.ListLaps;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests;

/// <summary>
/// Pins the JSON the dashboard parses off the read API, field by field.
/// </summary>
/// <remarks>
/// <para>
/// <b>The live wire has had this since it was written and the read wire has had nothing.</b>
/// <c>LiveViewContractShapeTests</c> exists because the dashboard's TypeScript is hand-written and
/// nothing in either toolchain connects it to the C# records: a rename compiles, passes every other
/// test, and reaches a race engineer as a column that has quietly gone blank, because JavaScript
/// reads a missing property as <c>undefined</c> rather than failing. The read contracts added in
/// #69 and #106 had exactly the same exposure and no such seam. This is it (#109).
/// </para>
/// <para>
/// Needs no database and no host: these are the response records and the file on disk. Both are
/// facts about the source tree, which is what makes this suite's other, heavier tests worth
/// leaving alone.
/// </para>
/// </remarks>
public sealed class ReadContractShapeTests
{
    /// <summary>One file of the RaceRoom app's telemetry folder.</summary>
    private static string TypeScript(string fileName)
    {
        // Up from tests/<suite>/bin/<config>/<tfm> to the repository root. Brittle-looking and
        // deliberately not made clever: the alternative is copying the file into the build output,
        // which would let the test pass against a stale copy of the thing it is checking.
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "web", "apps", "raceroom", "app", "telemetry", fileName));

        File.Exists(path).ShouldBeTrue($"the RaceRoom app should have {path}");
        return File.ReadAllText(path);
    }

    private static IEnumerable<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name);

    private static JsonElement Serialize<T>(T value) =>
        JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static TelemetrySampleResponse Sample(IReadOnlyDictionary<string, object>? channels = null) => new(
        SequenceNumber: 7,
        TimestampUtc: DateTimeOffset.UnixEpoch,
        Channels: channels ?? new Dictionary<string, object>());

    [Fact]
    public void A_stored_sample_carries_the_names_the_dashboard_reads()
    {
        var json = Serialize(Sample());

        PropertyNames(json).ShouldBe(
            ["sequenceNumber", "timestampUtc", "channels"],
            ignoreOrder: true);
    }

    [Fact]
    public void A_lap_and_its_page_carry_the_names_the_dashboard_reads()
    {
        PropertyNames(Serialize(new LapResponse(7, 104_500, IsValid: true, Details: JsonElement.Parse("{}")))).ShouldBe(
            ["lapNumber", "lapTimeMs", "isValid", "details"],
            ignoreOrder: true);

        PropertyNames(Serialize(new LapSamplesResponse(3, [Sample()]))).ShouldBe(
            ["lapNumber", "samples"],
            ignoreOrder: true);

        PropertyNames(Serialize(new TelemetryResponse(Guid.Empty, [new LapSamplesResponse(3, [Sample()])])))
            .ShouldBe(["sessionId", "laps"], ignoreOrder: true);
    }

    /// <summary>
    /// The channels cross as a map keyed by channel name, so a caller reads back exactly the
    /// names it asked for.
    /// </summary>
    [Fact]
    public void Requested_channels_cross_under_their_own_names()
    {
        var json = Serialize(Sample(new Dictionary<string, object>
        {
            ["tyreGripFl"] = 0.97f,
            ["camberFl"] = -0.06f,
        }));

        var channels = json.GetProperty("channels");
        channels.GetProperty("tyreGripFl").GetSingle().ShouldBe(0.97f);
        channels.GetProperty("camberFl").GetSingle().ShouldBe(-0.06f);
    }

    /// <summary>
    /// The dashboard's channel types are exactly the manifest's channels.
    /// </summary>
    /// <remarks>
    /// Two generators read the manifest, one for each language. CI checks that the TypeScript one has
    /// been run; this checks that the two agree on how a per-wheel or per-tread line becomes names.
    /// </remarks>
    [Fact]
    public void The_dashboards_channels_are_the_manifests()
    {
        var source = TypeScript("channels.gen.ts");

        var body = source[source.IndexOf("export interface RaceRoomSample {", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("\n}", StringComparison.Ordinal)];

        var declared = Regex.Matches(body, @"^\s{2}(\w+)\?:", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value)
            .ToList();

        declared.ShouldBe([.. RaceRoomChannels.All.Select(channel => channel.Name)]);
    }

    /// <summary>
    /// The corner order the dashboard indexes positionally, asserted against the generated columns.
    /// </summary>
    /// <remarks>
    /// FL, FR, RL, RR everywhere. The dashboard's `WHEELS` constant is a hand-written mirror of an
    /// order the manifest fixes by generating four columns per per-wheel channel in exactly that
    /// sequence, and getting it wrong swaps one side of the car for the other on every chart.
    /// </remarks>
    [Fact]
    public void The_manifest_orders_every_per_wheel_channel_front_left_first()
    {
        var grip = RaceRoomChannels.All
            .Where(channel => channel.Name.StartsWith("tyreGrip", StringComparison.Ordinal))
            .Select(channel => channel.Column)
            .ToList();

        grip.ShouldBe(["tyre_grip_fl", "tyre_grip_fr", "tyre_grip_rl", "tyre_grip_rr"]);

        TypeScript("contracts.ts").ShouldContain("export const WHEELS = ['FL', 'FR', 'RL', 'RR'] as const;");
    }
}
