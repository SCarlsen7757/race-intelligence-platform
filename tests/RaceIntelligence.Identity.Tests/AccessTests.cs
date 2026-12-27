using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests;

/// <summary>Who may call what. The endpoints are listed by the running app, so a new one cannot be missed.</summary>
[Collection(IdentityPostgresCollection.Name)]
public sealed class AccessTests(IdentityPostgresFixture fixture)
{
    private static readonly string[] OpenToAnyone = ["/admin/api/v1/account", "/admin/api/v1/setup", "/admin/api/v1/sign-in", "/admin/api/v1/sign-out"];

    private List<(string Path, string Method, bool NeedsLogin)> Endpoints() =>
    [
        .. fixture.App().Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.Select(method => (
                Path: string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment => segment.Parts[0] switch
                {
                    Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
                    Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart { Name: "id" or "keyId" } => Guid.NewGuid().ToString(),
                    _ => "x",
                })).Insert(0, "/"),
                Method: method,
                NeedsLogin: endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null))),
    ];

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, string path, string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is not ("GET" or "DELETE"))
        {
            request.Content = JsonContent.Create(new { });
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Everything_but_signing_in_needs_a_login()
    {
        var endpoints = Endpoints();
        endpoints.Count.ShouldBeGreaterThan(10);

        foreach (var (path, method, needsLogin) in endpoints.Where(endpoint => endpoint.Path.StartsWith("/admin/", StringComparison.Ordinal)))
        {
            needsLogin.ShouldBe(!OpenToAnyone.Contains(path), $"{method} {path}");
            if (needsLogin)
            {
                (await SendAsync(fixture.App().CreateBrowser(), path, method)).ShouldBe(HttpStatusCode.Unauthorized, $"{method} {path}");
                (await SendAsync(fixture.App().CreateService(), path, method)).ShouldBe(HttpStatusCode.Unauthorized, $"service key on {method} {path}");
            }
        }
    }

    [Fact]
    public async Task Only_the_service_key_opens_the_service_endpoints()
    {
        // The names of the simulators are for everybody, and the health of the service says nothing but one word.
        var endpoints = Endpoints()
            .Where(endpoint => endpoint.Path is not ("/sims" or "/health" or "/alive") && !endpoint.Path.StartsWith("/admin/", StringComparison.Ordinal))
            .ToList();
        endpoints.ShouldNotBeEmpty();

        foreach (var (path, method, _) in endpoints)
        {
            path.ShouldStartWith("/service/");
            (await SendAsync(fixture.App().CreateService("wrong"), path, method)).ShouldBe(HttpStatusCode.Unauthorized);
            (await fixture.Admin().SendAsync(new HttpMethod(method), path, new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task A_change_must_come_from_the_portals_own_page()
    {
        await using var app = await fixture.StartAppAsync();

        (string Header, string Value, bool Refused)[] cases =
        [
            ("Sec-Fetch-Site", "same-site", true),
            ("Sec-Fetch-Site", "cross-site", true),
            ("Origin", "https://localhost:3000", true),
            ("Origin", "null", true),
            ("X-Unrelated", "x", true),
            ("Sec-Fetch-Site", "same-origin", false),
            ("Origin", "https://localhost", false),
        ];

        foreach (var (header, value, refused) in cases)
        {
            var client = app.CreateClient();
            client.DefaultRequestHeaders.Add(header, value);

            // Signing in, so that a refusal is about the origin and not about a missing login.
            using var response = await client.PostAsJsonAsync("/admin/api/v1/sign-in", new { userName = "nobody", password = "wrong" });

            response.StatusCode.ShouldBe(refused ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized, $"{header}: {value}");
        }
    }

    [Fact]
    public void A_key_is_random_and_digested_the_same_way_every_time()
    {
        var key = CollectorKeyFormat.Create();

        key.ShouldNotBe(CollectorKeyFormat.Create());
        CollectorKeyFormat.Digest(key).ShouldBe(CollectorKeyFormat.Digest(key));
        CollectorKeyFormat.Digest(key).Length.ShouldBe(32);
    }
}
