using System.Text.Json;
using System.Text.Json.Serialization;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Dashboard.TestSupport;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Features.GetTiming;
using RaceIntelligence.Read.Api.Features.ListLaps;
using RaceIntelligence.Read.Api.Features.ListSessions;
using RaceIntelligence.Read.Api.Shared;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests;

/// <summary>What the read API sends has the names that the web pages read. Needs no database.</summary>
public sealed class ReadContractShapeTests
{
    private static readonly DashboardTypes Shared = DashboardTypes.In("packages/shared/src/history/contracts.ts");
    private static readonly DashboardTypes RaceRoom = DashboardTypes.In("apps/raceroom/app/telemetry/contracts.ts");

    [Theory]
    [InlineData(typeof(SessionPageResponse), "StoredSessionPage")]
    [InlineData(typeof(SessionResponse), "StoredSession")]
    [InlineData(typeof(RecordingResponse), "StoredRecording")]
    [InlineData(typeof(LapResponse), "StoredLap")]
    [InlineData(typeof(TelemetryResponse), "StoredTelemetry")]
    [InlineData(typeof(LapSamples), "StoredLapSamples")]
    [InlineData(typeof(RecordingTrend), "StoredTrend")]
    [InlineData(typeof(CarTiming), "CarTiming")]
    [InlineData(typeof(LapTiming), "LapTiming")]
    [InlineData(typeof(PitVisitTiming), "PitVisit")]
    public void The_pages_declare_the_fields_that_are_sent(Type sent, string declared) =>
        DashboardTypes.FieldsInJson(sent, JsonSerializerOptions.Web).ShouldBe(Shared.FieldsOf(declared), ignoreOrder: true);

    [Theory]
    [InlineData(typeof(OperatingWindow), "OperatingWindowRow")]
    [InlineData(typeof(DrivenLap), "DrivenLap")]
    public void The_pages_of_RaceRoom_declare_the_fields_that_are_sent(Type sent, string declared) =>
        DashboardTypes.FieldsInJson(sent, JsonSerializerOptions.Web).ShouldBe(RaceRoom.FieldsOf(declared), ignoreOrder: true);

    /// <summary>One list per channel, and a missing value is a null in its place, never left out.</summary>
    [Fact]
    public void Requested_channels_cross_as_one_list_each()
    {
        // The same options as the host, which leaves out properties that are null.
        var json = JsonSerializer.SerializeToElement(
            new TelemetryResponse(Guid.Empty, [new(1, 2, new Dictionary<string, IReadOnlyList<object?>> { ["gear"] = [4, 5], ["speed"] = [null, 50f] })]),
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
        DashboardTypes.In("apps/raceroom/app/telemetry/channels.gen.ts").FieldsOf("RaceRoomSample")
            .ShouldBe(RaceRoomChannels.All.Select(channel => channel.Name + "?"), "a car may not report a channel");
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

        RaceRoom.Text.ShouldContain("export const WHEELS = ['FL', 'FR', 'RL', 'RR'] as const;");
    }
}
