using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Support;

/// <summary>Shares the ingest suite's running AppHost with the identity HTTP tests.</summary>
internal sealed class IdentityTestClient(AspireAppFixture fixture)
{
    internal static IdentityTestClient For(AspireAppFixture fixture)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");
        return new IdentityTestClient(fixture);
    }

    /// <summary>A unique suffix per test, so one running service can host every case.</summary>
    internal static string Unique() => Guid.CreateVersion7().ToString("N")[..12];

    internal async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Api-Key", AspireAppFixture.IdentityApiKey);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await fixture.IdentityClient.SendAsync(request, TestContext.Current.CancellationToken);
    }

    internal async Task<Guid> CreatePersonAsync(string displayName)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/v1/people", new { displayName });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<PersonPayload>(TestContext.Current.CancellationToken);
        created.ShouldNotBeNull();
        return created.Id;
    }
}

internal sealed record AliasPayload(string SimKey, string SimDriverId, DateTimeOffset CreatedAt);

internal sealed record PersonPayload(
    Guid Id,
    string DisplayName,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AliasPayload> Aliases);
