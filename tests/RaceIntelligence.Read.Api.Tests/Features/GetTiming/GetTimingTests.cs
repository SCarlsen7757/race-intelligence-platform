using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Features.GetTiming;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.GetTiming;

[Collection(ReadAppCollection.Name)]
public sealed class GetTimingTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task The_whole_field_comes_back_in_order_and_in_parts()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var ct = TestContext.Current.CancellationToken;
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        TimingEntry[] entries =
        [
            new() { EntryNumber = 0, IsLocal = true, DisplayName = "Me" },
            new() { EntryNumber = 1, IsLocal = false, DisplayName = "Anna" },
        ];
        await seed.TimingAsync(id, entries, [.. new[] { 2, 0, 1 }.Select(number => new TimingSnapshot
        {
            SnapshotNumber = number,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Cars = [.. entries.Select(entry => new TimingCar { EntryNumber = entry.EntryNumber, BestLapTimeMs = 91_500.5f })],
        })]);

        async Task<TimingResponse> ReadAsync(string query) =>
            (await fixture.ReadClient.GetFromJsonAsync<TimingResponse>($"/api/v1/sessions/{id}/timing{query}", ct))!;

        var first = await ReadAsync("?limit=2");
        first.Entries.ShouldBe(entries);
        first.Snapshots.Select(snapshot => snapshot.SnapshotNumber).ShouldBe([0, 1]);
        first.Snapshots[0].Cars.Select(car => car.BestLapTimeMs).ShouldBe([91_500.5f, 91_500.5f]);

        var rest = await ReadAsync($"?limit=2&from={first.Next}");
        rest.Snapshots.ShouldHaveSingleItem().SnapshotNumber.ShouldBe(2);
        rest.Next.ShouldBeNull();
        (await ReadAsync("")).Snapshots.Count.ShouldBe(3);
        (await ReadAsync("?limit=3")).Next.ShouldBeNull();
    }

    [Fact]
    public async Task An_unknown_session_and_too_many_at_once_are_refused()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var ct = TestContext.Current.CancellationToken;

        using var unknown = await fixture.ReadClient.GetAsync($"/api/v1/sessions/{Guid.CreateVersion7()}/timing", ct);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var id = await new Seed(fixture).SessionAsync();
        foreach (var limit in new[] { 0, 601 })
        {
            using var response = await fixture.ReadClient.GetAsync($"/api/v1/sessions/{id}/timing?limit={limit}", ct);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
    }
}
