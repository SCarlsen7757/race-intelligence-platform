using System.Net;
using System.Text.Json;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Read.Api.Features.GetLapTelemetry;
using RaceIntelligence.Read.Api.Shared;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.GetLapTelemetry;

/// <summary>End-to-end tests for reading stored telemetry back out of a real database.</summary>
[Collection(ReadAppCollection.Name)]
public sealed class TelemetryReadEndpointsTests(ReadAppFixture fixture)
{
    /// <summary>Reads the given query and returns the one lap it is expected to hold.</summary>
    /// <remarks>
    /// The response is keyed by lap even for a single lap — see <see cref="TelemetryResponse"/> —
    /// so most tests here want the one entry rather than the envelope.
    /// </remarks>
    private async Task<LapSamples> OneLapAsync(string query)
    {
        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(query);

        response.ShouldNotBeNull();
        return response.Laps.ShouldHaveSingleItem();
    }

    private static double[] Numbers(LapSamples lap, string channel) =>
        [.. lap.Channels[channel].Select(value => ((JsonElement)value!).GetDouble())];

    [Fact]
    public async Task a_lap_comes_back_with_every_sample_in_sequence_order()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 2, count: 25);

        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(
            $"/api/v1/recordings/{id}/telemetry?lap=2&channels=sequenceNumber");

        response.ShouldNotBeNull();
        response.RecordingId.ShouldBe(id);

        var lap = response.Laps.ShouldHaveSingleItem();
        lap.LapNumber.ShouldBe(2);
        lap.SampleCount.ShouldBe(25);
        Numbers(lap, "sequenceNumber").ShouldBe(Enumerable.Range(0, 25).Select(i => (double)i));
    }

    [Fact]
    public async Task the_values_that_went_in_are_the_values_that_come_back()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 10);

        var lap = await OneLapAsync($"/api/v1/recordings/{id}/telemetry?lap=1&channels=sequenceNumber,speed,throttle,lapNumber,gear,simulationTime,brake");

        // The whole point of the round trip: MessagePack in through the collector's contract, a
        // binary COPY into Postgres, JSON out through this one, and the numbers survive.
        lap.SampleCount.ShouldBe(10);
        for (int i = 0; i < lap.SampleCount; i++)
        {
            Numbers(lap, "speed")[i].ShouldBe(Seed.SpeedFor(i), tolerance: 0.001);
            Numbers(lap, "throttle")[i].ShouldBe(Seed.ThrottleFor(i), tolerance: 0.001);
            Numbers(lap, "lapNumber")[i].ShouldBe(1);
            Numbers(lap, "gear")[i].ShouldBe(4);
            Numbers(lap, "simulationTime")[i].ShouldBe(i * 0.1, tolerance: 0.0001);
            Numbers(lap, "brake")[i].ShouldBe(0, "a pedal at rest is a reading, not a missing one");
        }
    }

    /// <summary>A sample has 175 channels, and a chart needs three of them.</summary>
    [Fact]
    public async Task a_lap_carries_no_channels_unless_they_are_asked_for()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3);

        var lap = await OneLapAsync($"/api/v1/recordings/{id}/telemetry?lap=1");
        lap.SampleCount.ShouldBe(3);
        lap.Channels.ShouldBeEmpty();
    }

    [Fact]
    public async Task the_channels_asked_for_come_back_under_their_own_names()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3);

        var lap = await OneLapAsync($"/api/v1/recordings/{id}/telemetry?lap=1&channels=tyreGripFl,camberFl");

        var channels = lap.Channels;
        channels.Keys.ShouldBe(["tyreGripFl", "camberFl"], ignoreOrder: true);

        Numbers(lap, "tyreGripFl")[0].ShouldBe(0.97, tolerance: 0.001);
        Numbers(lap, "camberFl")[0].ShouldBe(Seed.CamberFor(0), tolerance: 0.0001);
    }

    /// <summary>
    /// A group resolves to every channel in it, because that is how a chart asks: a suspension
    /// chart wants "suspension", not a list of names it would have to keep in step with the
    /// manifest.
    /// </summary>
    /// <remarks>
    /// Asserted on what came back rather than on the whole group, because most of the group is
    /// unreported in the seeded data and an unreported channel is omitted — the same rule the rest
    /// of this wire follows. What the group buys is that <c>camberFl</c> arrives without having been
    /// named, and that nothing outside the group does.
    /// </remarks>
    [Fact]
    public async Task a_group_name_resolves_to_the_channels_in_it_and_no_others()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 2);

        var lap = await OneLapAsync($"/api/v1/recordings/{id}/telemetry?lap=1&channels=suspension");

        var channels = lap.Channels;

        channels.Keys.ShouldContain("camberFl");
        channels.Keys.ShouldNotContain("tyreGripFl");
        channels.Keys.ShouldBeSubsetOf(RaceRoomChannels.ByGroup["suspension"]);
    }

    /// <summary>
    /// A misspelling is refused by name. Silently returning fewer channels would draw a chart with a
    /// line missing and say nothing about why.
    /// </summary>
    [Fact]
    public async Task an_unknown_channel_is_a_400_naming_it()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();

        using var response = await fixture.ReadClient.GetAsync(
            $"/api/v1/recordings/{id}/telemetry?lap=1&channels=tyreGripFl,tyreGrpFl");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("tyreGrpFl");
    }

    [Fact]
    public async Task only_the_requested_lap_comes_back()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 5, startSequence: 0);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 7, startSequence: 100);

        var lap = await OneLapAsync($"/api/v1/recordings/{id}/telemetry?lap=2&channels=lapNumber");

        Numbers(lap, "lapNumber").ShouldBe(Enumerable.Repeat(2d, 7));
    }

    [Fact]
    public async Task omitting_the_lap_is_refused_rather_than_defaulted()
    {
        var id = await new Seed(fixture).SessionAsync();

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{id}/telemetry");

        // Defaulting to lap 1 would answer a question nobody asked, convincingly.
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task a_lap_with_no_samples_is_a_404_rather_than_an_empty_chart()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3);

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{id}/telemetry?lap=99");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task telemetry_for_an_unknown_session_is_a_404()
    {
        var response = await fixture.ReadClient.GetAsync(
            $"/api/v1/recordings/{Guid.CreateVersion7()}/telemetry?lap=1");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// The overlay this endpoint exists for: several laps, one round trip, each kept separate.
    /// </summary>
    [Fact]
    public async Task several_laps_come_back_keyed_and_in_ascending_order()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 5, startSequence: 0);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 7, startSequence: 100);
        await seed.TelemetryAsync(id, lapNumber: 3, count: 4, startSequence: 200);

        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(
            $"/api/v1/recordings/{id}/telemetry?lap=3,1&channels=lapNumber");

        response.ShouldNotBeNull();
        response.Laps.Select(l => l.LapNumber).ShouldBe([1, 3]);
        response.Laps[0].SampleCount.ShouldBe(5);
        response.Laps[1].SampleCount.ShouldBe(4);
        response.Laps.ShouldAllBe(l => Numbers(l, "lapNumber").All(number => number == l.LapNumber));
    }

    [Theory]
    [InlineData("lap=")]
    [InlineData("lap=1&lap=2")]
    [InlineData("lap=1,2&lap=3")]
    [InlineData("lap=1,,2")]
    [InlineData("lap=1, ")]
    [InlineData("lap=,1")]
    [InlineData("lap=2147483648")]
    public async Task invalid_lap_lists_are_rejected_before_session_lookup(string query)
    {
        using var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{Guid.NewGuid()}/telemetry?{query}");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("lap");
    }

    [Fact]
    public async Task duplicates_do_not_count_towards_the_lap_limit()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        for (int lap = 1; lap <= 8; lap++)
        {
            await seed.TelemetryAsync(id, lap, 1, startSequence: lap);
        }

        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(
            $"/api/v1/recordings/{id}/telemetry?lap=1,2,3,4,5,6,7,8,1");
        response.ShouldNotBeNull().Laps.Count.ShouldBe(8);
    }

    [Fact]
    public async Task laps_can_be_comma_separated_and_repeats_collapse()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3, startSequence: 0);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 3, startSequence: 100);

        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(
            $"/api/v1/recordings/{id}/telemetry?lap=2,1,2");

        response.ShouldNotBeNull();
        response.Laps.Select(l => l.LapNumber).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task channels_stay_aligned_with_their_samples_across_laps()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3, startSequence: 100);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 5, startSequence: 0);

        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(
            $"/api/v1/recordings/{id}/telemetry?lap=2,1&channels=sequenceNumber,camberFl");

        response.ShouldNotBeNull();

        response.Laps.Select(l => l.LapNumber).ShouldBe([1, 2]);
        Numbers(response.Laps[0], "sequenceNumber").ShouldBe([100, 101, 102]);
        Numbers(response.Laps[1], "sequenceNumber").ShouldBe([0, 1, 2, 3, 4]);
        foreach (var lap in response.Laps)
        {
            foreach (var (sequence, camber) in Numbers(lap, "sequenceNumber").Zip(Numbers(lap, "camberFl")))
            {
                camber.ShouldBe(Seed.CamberFor((long)sequence), tolerance: 0.0001);
            }
        }
    }

    [Fact]
    public async Task sample_limit_applies_to_each_lap_independently()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        const int count = 24_001;
        for (int lap = 1; lap <= 3; lap++)
        {
            await SeedRowsAsync(seed, id, lap, count, (lap - 1) * count);
        }

        var result = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>(
            $"/api/v1/recordings/{id}/telemetry?lap=1,2,3");
        result.ShouldNotBeNull().Laps.Select(l => l.SampleCount).ShouldBe([count, count, count]);
    }

    [Fact]
    public async Task a_lap_at_the_limit_is_readable_but_one_more_sample_rejects_the_overlay()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        const int limit = TelemetryLimits.MaxSamplesPerLap;
        await seed.TelemetryAsync(id, 1, 1);
        await SeedRowsAsync(seed, id, 2, limit, 1);
        var url = $"/api/v1/recordings/{id}/telemetry";
        (await OneLapAsync($"{url}?lap=2")).SampleCount.ShouldBe(limit);

        await seed.TelemetryAsync(id, 2, 1, limit + 1);
        using var response = await fixture.ReadClient.GetAsync($"{url}?lap=1,2");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain($"Lap 2 holds {limit + 1} samples");
    }

    [Fact]
    public async Task a_part_of_the_samples_can_be_read_of_more_laps_than_whole_ones()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        for (int lap = 1; lap <= 9; lap++)
        {
            await seed.TelemetryAsync(id, lap, 16, (lap - 1) * 16);
        }

        var url = $"/api/v1/recordings/{id}/telemetry?lap=1,2,3,4,5,6,7,8,9&channels=sequenceNumber";
        var response = await fixture.ReadClient.GetFromJsonAsync<TelemetryResponse>($"{url}&every=2");

        response.ShouldNotBeNull().Laps.Select(lap => lap.SampleCount).ShouldAllBe(count => count == 8);
        Numbers(response.Laps[1], "sequenceNumber").ShouldBe([16, 17, 18, 19, 20, 21, 22, 23]);

        using var whole = await fixture.ReadClient.GetAsync(url);
        whole.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await whole.Content.ReadAsStringAsync()).ShouldContain("names 9 laps");
        using var none = await fixture.ReadClient.GetAsync($"{url}&every=0");
        none.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await none.Content.ReadAsStringAsync()).ShouldContain("every");
    }

    [Fact]
    public async Task many_laps_with_too_many_samples_are_refused_with_the_number()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        const int limit = TelemetryLimits.MaxSamplesOfManyLaps;
        await SeedRowsAsync(seed, id, 1, limit / 2, 0);
        await SeedRowsAsync(seed, id, 2, limit / 2 + 1, limit / 2);

        using var refused = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{id}/telemetry?lap=1,2&every=1");
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync()).ShouldContain($"{limit + 1} samples");
        using var half = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{id}/telemetry?lap=1,2&every=2");
        half.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task SeedRowsAsync(Seed seed, Guid id, int lap, int count, int start)
    {
        const int batchSize = 2_000;
        for (int offset = 0; offset < count; offset += batchSize)
        {
            await seed.TelemetryAsync(id, lap, Math.Min(batchSize, count - offset), start + offset);
        }
    }

    /// <summary>
    /// Every missing lap is named at once. Fixing an overlay one round trip at a time is the
    /// experience this avoids.
    /// </summary>
    [Fact]
    public async Task a_404_names_every_lap_that_has_no_samples()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3);

        using var response = await fixture.ReadClient.GetAsync(
            $"/api/v1/recordings/{id}/telemetry?lap=1,98,99");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var body = await response.Content.ReadAsStringAsync();
        using var problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("detail").GetString().ShouldBe($"Recording '{id}' has no telemetry for laps 98, 99.");
    }

    /// <summary>
    /// "Read the session by naming every lap" is the request this endpoint's whole design refuses,
    /// arriving by a different door.
    /// </summary>
    [Fact]
    public async Task naming_more_laps_than_the_ceiling_is_refused()
    {
        var id = await new Seed(fixture).SessionAsync();

        var laps = string.Join(",", Enumerable.Range(1, TelemetryLimits.MaxLapsPerRequest + 1));

        using var response = await fixture.ReadClient.GetAsync(
            $"/api/v1/recordings/{id}/telemetry?lap={laps}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task a_lap_that_is_not_a_number_is_refused_by_name()
    {
        var id = await new Seed(fixture).SessionAsync();

        using var response = await fixture.ReadClient.GetAsync(
            $"/api/v1/recordings/{id}/telemetry?lap=1,two");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("two");
    }
}
