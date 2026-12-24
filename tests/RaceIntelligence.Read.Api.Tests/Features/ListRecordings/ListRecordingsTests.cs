using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Read.Api.Features.ListRecordings;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.ListRecordings;

[Collection(ReadAppCollection.Name)]
public sealed class ListRecordingsTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task the_listing_returns_the_newest_session_first()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        var anchor = DateTimeOffset.UtcNow;

        var older = await seed.SessionAsync(startedAt: anchor.AddHours(-2));
        var newer = await seed.SessionAsync(startedAt: anchor.AddHours(-1));

        var page = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>("/api/v1/recordings?limit=200");

        page.ShouldNotBeNull();

        var ids = page.Recordings.Select(s => s.RecordingId).ToList();
        ids.ShouldContain(older);
        ids.ShouldContain(newer);

        // Relative order, not absolute position: this database is shared with every other test in
        // the assembly, so asserting "newer is first overall" would make this test depend on what
        // else happened to run.
        ids.IndexOf(newer).ShouldBeLessThan(ids.IndexOf(older));
    }

    [Fact]
    public async Task the_before_cursor_excludes_what_the_previous_page_ended_on()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        var anchor = DateTimeOffset.UtcNow;

        var first = await seed.SessionAsync(startedAt: anchor.AddHours(-1));
        await seed.SessionAsync(startedAt: anchor.AddHours(-3));

        var page = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>(
            $"/api/v1/recordings?before={Uri.EscapeDataString(anchor.AddHours(-2).ToString("O"))}&limit=200");

        page.ShouldNotBeNull();
        page.Recordings.Select(s => s.RecordingId).ShouldNotContain(first);
    }

    [Fact]
    public async Task sessions_with_the_same_start_time_span_pages_without_gaps_or_repeats()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        var started = DateTimeOffset.UnixEpoch.AddDays(10);
        var left = await seed.SessionAsync(started);
        var right = await seed.SessionAsync(started);
        var cutoff = Uri.EscapeDataString(started.AddDays(1).ToString("O"));

        var first = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>(
            $"/api/v1/recordings?limit=1&before={cutoff}");
        first.ShouldNotBeNull();
        var last = first.Recordings.ShouldHaveSingleItem();
        first.NextBefore.ShouldBe(started);
        first.NextBeforeId.ShouldBe(last.RecordingId);

        var before = Uri.EscapeDataString(first.NextBefore.GetValueOrDefault().ToString("O"));
        var second = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>(
            $"/api/v1/recordings?limit=1&before={before}&beforeId={first.NextBeforeId}");
        second.ShouldNotBeNull();
        var next = second.Recordings.ShouldHaveSingleItem();
        new[] { last.RecordingId, next.RecordingId }.ShouldBe([left, right], ignoreOrder: true);
        second.NextBefore.ShouldBeNull();
        second.NextBeforeId.ShouldBeNull();
    }

    [Fact]
    public async Task a_layout_leaves_out_sessions_driven_elsewhere()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var here = await new Seed(fixture).SessionAsync();
        var all = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>("/api/v1/recordings?limit=200");
        var layout = all.ShouldNotBeNull().Recordings.Single(s => s.RecordingId == here).LayoutId.ShouldNotBeNull();

        var same = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>($"/api/v1/recordings?limit=200&layoutId={layout}");
        same.ShouldNotBeNull().Recordings.Select(s => s.RecordingId).ShouldContain(here);
        same.Recordings.ShouldAllBe(s => s.LayoutId == layout);

        var other = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>($"/api/v1/recordings?layoutId={Guid.CreateVersion7()}");
        other.ShouldNotBeNull().Recordings.ShouldBeEmpty();
    }

    [Fact]
    public async Task a_cursor_id_requires_a_timestamp()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        using var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings?beforeId={Guid.CreateVersion7()}");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task a_page_with_more_rows_reports_a_cursor_and_a_short_one_does_not()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        await seed.SessionAsync();
        await seed.SessionAsync();

        var full = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>("/api/v1/recordings?limit=1");
        full.ShouldNotBeNull();
        full.Recordings.Count.ShouldBe(1);
        full.NextBefore.ShouldNotBeNull();

        // Far enough back that nothing precedes it, so the page is short and the listing ends.
        var empty = await fixture.ReadClient.GetFromJsonAsync<RecordingPageResponse>(
            $"/api/v1/recordings?before={Uri.EscapeDataString(DateTimeOffset.UnixEpoch.ToString("O"))}");
        empty.ShouldNotBeNull();
        empty.Recordings.ShouldBeEmpty();
        empty.NextBefore.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    public async Task a_limit_outside_the_accepted_range_is_refused(int limit)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings?limit={limit}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
