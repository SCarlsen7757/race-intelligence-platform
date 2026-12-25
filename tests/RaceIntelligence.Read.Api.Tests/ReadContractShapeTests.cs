using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Features.GetTiming;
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
    private static string TypeScript(string fileName) => WebFile("apps", "raceroom", "app", "telemetry", fileName);

    private static string WebFile(params string[] pathInWeb)
    {
        // Up from tests/<suite>/bin/<config>/<tfm> to the repository root. Brittle-looking and
        // deliberately not made clever: the alternative is copying the file into the build output,
        // which would let the test pass against a stale copy of the thing it is checking.
        var path = Path.GetFullPath(Path.Combine(
            [AppContext.BaseDirectory, "..", "..", "..", "..", "..", "web", .. pathInWeb]));

        File.Exists(path).ShouldBeTrue($"the dashboard should have {path}");
        return File.ReadAllText(path);
    }

    private static IEnumerable<string> PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name);

    private static JsonElement Serialize<T>(T value) =>
        JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void A_lap_and_its_page_carry_the_names_the_dashboard_reads()
    {
        PropertyNames(Serialize(new LapResponse(7, 104_500, IsValid: true, Details: JsonElement.Parse("{}")))).ShouldBe(
            ["lapNumber", "lapTimeMs", "isValid", "details"],
            ignoreOrder: true);

        var lap = new LapSamplesResponse(3, 0, new Dictionary<string, IReadOnlyList<object?>>());
        PropertyNames(Serialize(lap)).ShouldBe(["lapNumber", "sampleCount", "channels"], ignoreOrder: true);

        PropertyNames(Serialize(new TelemetryResponse(Guid.Empty, [lap])))
            .ShouldBe(["recordingId", "laps"], ignoreOrder: true);
    }

    /// <summary>The timing has the same names in both languages.</summary>
    [Fact]
    public void The_dashboard_declares_the_timing_that_is_sent()
    {
        var contracts = WebFile("packages", "shared", "src", "history", "contracts.ts");

        var lap = new LapTiming(1, null, null, null, [], null);
        var visit = new PitVisitTiming(1, 2, 25, Stopped: true);
        var car = new CarTiming(1, [], Guid.Empty, "", IsComputer: true, null, null, null, null, null, null, null, DriverFinishStatus.None, [lap], [visit]);

        PropertyNames(Serialize(car)).ShouldBe(Declared(contracts, nameof(CarTiming)), ignoreOrder: true);
        PropertyNames(Serialize(lap)).ShouldBe(Declared(contracts, nameof(LapTiming)), ignoreOrder: true);
        PropertyNames(Serialize(visit)).ShouldBe(Declared(contracts, nameof(PitVisit)), ignoreOrder: true);
    }

    /// <summary>What the Car tab and the track map read, from the shared half and from RaceRoom's own.</summary>
    [Fact]
    public void The_dashboard_declares_the_trend_the_working_ranges_and_the_map_lap_that_are_sent()
    {
        var trend = new RecordingTrend([1], new Dictionary<string, IReadOnlyList<object?>>());
        PropertyNames(Serialize(trend)).ShouldBe(
            Declared(WebFile("packages", "shared", "src", "history", "contracts.ts"), "StoredTrend"), ignoreOrder: true);

        var window = new OperatingWindow(0, 1, 2, 3, 4, 5, 6, 7);
        PropertyNames(Serialize(window)).ShouldBe(
            Declared(TypeScript("contracts.ts"), "OperatingWindowRow"), ignoreOrder: true);

        PropertyNames(Serialize(new DrivenLap(Guid.Empty, 1))).ShouldBe(
            Declared(TypeScript("contracts.ts"), "DrivenLap"), ignoreOrder: true);
    }

    private static IEnumerable<string> Declared(string contracts, string name)
    {
        var body = contracts[contracts.IndexOf($"export interface {name} {{", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("\n}", StringComparison.Ordinal)];
        return Regex.Matches(body, @"^\s{2}(?:readonly )?(\w+)\??:", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value);
    }

    /// <summary>One list per channel, and a missing value is a null in its place, never left out.</summary>
    [Fact]
    public void Requested_channels_cross_as_one_list_each()
    {
        static StoredSample Sample(params (string Name, object Value)[] channels) =>
            new(0, DateTimeOffset.UnixEpoch, channels.ToDictionary(c => c.Name, c => c.Value));

        // The same options as the host, which leaves out properties that are null.
        var json = JsonSerializer.SerializeToElement(
            TelemetryResponse.From(Guid.Empty, [new LapSamples(1, [Sample(("gear", 4)), Sample(("speed", 50f), ("gear", 5))])]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

        json.GetProperty("laps")[0].GetProperty("channels").GetRawText().ShouldBe("""{"gear":[4,5],"speed":[null,50]}""");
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
