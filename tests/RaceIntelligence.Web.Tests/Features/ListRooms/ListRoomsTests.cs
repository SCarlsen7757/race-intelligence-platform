using System.Net;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Features.ListRooms;

public sealed class ListRoomsTests
{
    /// <summary>
    /// The room list is the dashboard's first paint, and it now happens across origins. Without the
    /// header the browser discards a perfectly good 200 and the landing page stays empty.
    /// </summary>
    [Fact]
    public async Task The_room_list_carries_a_cors_header_for_the_dashboard_origin()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/live/rooms");
        request.Headers.Add("Origin", LiveHubServer.AllowedOrigin);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("Access-Control-Allow-Origin")
            .ShouldHaveSingleItem()
            .ShouldBe(LiveHubServer.AllowedOrigin);
    }

    /// <summary>
    /// And an unlisted origin gets no such header, so the browser refuses to hand the body to the
    /// page. The response is still a 200 — CORS is enforced in the browser, not by the server — so
    /// the absence of the header is the whole assertion.
    /// </summary>
    [Fact]
    public async Task The_room_list_carries_no_cors_header_for_an_unlisted_origin()
    {
        await using var server = await LiveHubServer.StartAsync();

        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/live/rooms");
        request.Headers.Add("Origin", "http://not-the-dashboard.test");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }
}
