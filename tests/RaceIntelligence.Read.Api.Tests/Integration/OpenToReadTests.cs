using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Integration;

[Collection(ReadAppCollection.Name)]
public sealed class OpenToReadTests(ReadAppFixture fixture)
{
    /// <summary>
    /// A key would have to be in the page to be of use, where it is no secret. But without this header no browser gives
    /// the answer to the page of another site.
    /// </summary>
    [Fact]
    public async Task Anybody_can_read_without_a_key_but_not_through_the_page_of_another_site()
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sessions?limit=1");
        message.Headers.Add("Origin", "https://another-site.example");

        using var response = await fixture.ReadClient.SendAsync(message, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }
}
