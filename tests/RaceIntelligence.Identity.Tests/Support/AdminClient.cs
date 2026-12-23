using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Support;

/// <summary>A signed-in admin using the portal.</summary>
public sealed class AdminClient(HttpClient browser)
{
    internal static string Unique() => Guid.CreateVersion7().ToString("N")[^12..];

    internal async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await browser.SendAsync(request);
    }

    internal async Task<Guid> CreatePersonAsync(string displayName)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/v1/people", new { displayName });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<PersonPayload>();
        return created.ShouldNotBeNull().Id;
    }

    internal async Task<PersonPayload> GetPersonAsync(Guid id) =>
        (await browser.GetFromJsonAsync<PersonPayload>($"/api/v1/people/{id}")).ShouldNotBeNull();

    internal async Task<IssuedKeyPayload> IssueKeyAsync(Guid personId, string label = "Gaming PC")
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/v1/people/{personId}/keys", new { label });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<IssuedKeyPayload>()).ShouldNotBeNull();
    }
}

internal sealed record AliasPayload(string SimKey, string SimDriverId, DateTimeOffset CreatedAt);

internal sealed record KeyPayload(Guid Id, string Label, DateTimeOffset CreatedAt, DateTimeOffset? RevokedAt);

internal sealed record IssuedKeyPayload(KeyPayload Key, string Secret);

internal sealed record PersonPayload(
    Guid Id,
    string DisplayName,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AliasPayload> Aliases,
    IReadOnlyList<string> UploadSims,
    IReadOnlyList<KeyPayload> Keys);

internal sealed record AccountPayload(string? UserName, bool NeedsSetup);
