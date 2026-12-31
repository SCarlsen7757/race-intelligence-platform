using System.Text.Json;
using RaceIntelligence.Dashboard.TestSupport;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Bus;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Integration;

/// <summary>The rows of the timing are sent as a table, and both the hubs and the web pages make rows of it again.</summary>
public sealed class TowerTableTests
{
    /// <summary>What the hub sends and which rows it stands for. The test of <c>readMessage.ts</c> reads the same file.</summary>
    private const string Example = "packages/shared/src/live/towerSnapshot.gen.json";

    private static readonly JsonSerializerOptions Indented = new(LiveViewJson.Default) { WriteIndented = true, NewLine = "\n" };

    /// <summary>
    /// One with everything, one with real zeros and a lap that didn't count, and one of which nothing is known. No two
    /// fields of the same type have the same value in every row, so that two that are swapped are noticed.
    /// </summary>
    private static readonly TowerRow[] Rows =
    [
        new("4242", "Kimi Räikkönen", false, 11, "8600", "9001", 3, 2, 12, 0.42420003f, 92750.0625, 91125.4027, true,
            [30500.123, null, null], [30125, 60250.5, 92750.0625], [29875, 59500, 91125.4027], 1250.75, false, 1, 4, 0, 5, LiveDataTier.Self),
        new("7", "Zoë \"Zed\" 山本", true, 0, "8600", null, 4, 1, 0, 0, null, null, false,
            [null, null, null], [], [], 0, false, 0, 0, 0, 0, LiveDataTier.Observed),
        new("1", "", false, null, null, null, null, null, null, null, null, null, null,
            [], [], [], null, null, -1, null, -1, null, LiveDataTier.Observed),
    ];

    private static TowerSnapshotMessage Timing(IReadOnlyList<TowerRow> rows) => new(
        "room-1", new DateTimeOffset(2026, 8, 16, 12, 34, 56, 789, TimeSpan.Zero), 123.5, 0.25, rows, [new(0, false), new(0.5f, null)]);

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, LiveViewJson.Default);

    /// <summary>Writes the file again when it is not what the hub sends now, so that it is never edited by hand.</summary>
    [Fact]
    public void The_example_that_the_web_pages_are_tested_with_is_what_the_hub_sends()
    {
        var sent = JsonSerializer.Serialize(new { message = (LiveViewMessage)Timing(Rows), rows = Rows }, Indented) + "\n";

        if (DashboardTypes.TextOf(Example) != sent)
        {
            File.WriteAllText(DashboardTypes.PathOf(Example), sent);
            Assert.Fail($"web/{Example} was not what the hub sends. It is written again: run the tests of the web pages, and commit it.");
        }
    }

    [Fact]
    public void Every_field_of_a_row_is_a_column()
    {
        var table = JsonSerializer.SerializeToElement<LiveViewMessage>(Timing(Rows), LiveViewJson.Default).GetProperty("drivers");

        var columns = table.GetProperty("columns").EnumerateArray().Select(name => name.GetString()!).ToList();
        columns.ShouldBe(DashboardTypes.FieldsInJson(typeof(TowerRow), LiveViewJson.Default).Select(field => field.TrimEnd('?')));
        table.GetProperty("rows").EnumerateArray().Select(row => row.GetArrayLength()).ShouldAllBe(length => length == columns.Count);
    }

    /// <summary>The keeper sends it over Redis in the same form.</summary>
    [Fact]
    public void A_hub_gets_the_rows_of_the_keeper()
    {
        var sent = Json(new KeeperEnvelope(1, 2, new ForViewers(Timing(Rows))));

        var message = JsonSerializer.Deserialize<KeeperEnvelope>(sent, LiveViewJson.Default)!.Message
            .ShouldBeOfType<ForViewers>().Message.ShouldBeOfType<TowerSnapshotMessage>();

        // As text, since the arrays in the records are only equal when they are the same.
        Json(message.Drivers.ToArray()).ShouldBe(Json(Rows));
        Json(message.Sectors).ShouldBe(Json(Timing(Rows).Sectors));
    }

    /// <summary>
    /// The compression of the socket looks back 32 KB. The timing before this one has to be within that, with the
    /// telemetry of a few drivers that was sent in between, or each costs five times as much.
    /// </summary>
    [Fact]
    public void The_timing_of_a_full_field_with_long_names_leaves_room_for_telemetry()
    {
        // Every letter that isn't ASCII takes six bytes.
        var car = Rows[0] with
        {
            DisplayName = "Константин Рождественски",
            CurrentSectorMs = [30500.1231, 60250.5432, 92750.0625],
            PreviousSectorMs = [30125.4567, 60250.5432, 92750.0625],
            BestSectorMs = [29875.4567, 59500.5432, 91125.4027],
        };
        TowerRow[] field = [.. Enumerable.Range(1, 60).Select(i => car with { DriverKey = $"76561198{i:000000000}", Position = i })];

        JsonSerializer.SerializeToUtf8Bytes<LiveViewMessage>(Timing(field), LiveViewJson.Default).Length.ShouldBeLessThan(24 * 1024);
    }

    /// <summary>The hub asks for everything again then, and doesn't show values in the wrong place.</summary>
    [Fact]
    public void A_row_without_a_value_for_every_column_is_refused()
    {
        var sent = Json<LiveViewMessage>(Timing(Rows)).Replace("[\"4242\",", "[", StringComparison.Ordinal);

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<LiveViewMessage>(sent, LiveViewJson.Default)).Message.ShouldContain("columns");
    }

    [Fact]
    public void An_empty_room_has_no_rows() =>
        JsonSerializer.Deserialize<LiveViewMessage>(Json<LiveViewMessage>(Timing([])), LiveViewJson.Default)
            .ShouldBeOfType<TowerSnapshotMessage>().Drivers.ShouldBeEmpty();
}
