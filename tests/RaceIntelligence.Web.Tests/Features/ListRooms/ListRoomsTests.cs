using System.Net;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Features.ListRooms;

public sealed class ListRoomsTests
{
    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Forbidden)]
    public async Task Only_the_pages_on_the_hubs_own_address_can_read_the_list(bool ownPage, HttpStatusCode expected)
    {
        await using var server = await LiveHubServer.StartAsync();
        using var client = new HttpClient { BaseAddress = server.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "live/rooms");
        request.Headers.Add("Origin", ownPage ? $"https://{server.BaseAddress.Authority}" : "https://another-site.test");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expected);
    }
}
