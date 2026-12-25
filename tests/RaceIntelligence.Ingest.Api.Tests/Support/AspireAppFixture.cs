using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Containers.TestSupport;

namespace RaceIntelligence.Ingest.Api.Tests.Support;

/// <summary>
/// Boots the real AppHost graph (Postgres container + ingest API, via <see cref="RaceIntelligence.AppHost"/>)
/// for the whole test assembly, using <c>Aspire.Hosting.Testing</c>'s
/// <see cref="DistributedApplicationTestingBuilder"/>.
/// </summary>
/// <remarks>
/// Without Docker, everything here skips the test that uses it, so a test needs no guard of its own. Any other
/// failure, or any failure at all on a build server, fails the tests.
/// </remarks>
public sealed class AspireAppFixture : IAsyncLifetime
{
    /// <summary>
    /// The key of the driver the identity service creates for development. Set here, so that the
    /// AppHost does not generate the secret and write it to the developer's own user secrets.
    /// </summary>
    public const string ApiKey = "test-fixture-api-key";

    private DistributedApplication? _app;
    private string? _skipReason;

    /// <summary>An <see cref="HttpClient"/> pointed at the running ingest API's plaintext HTTP endpoint, resolved via Aspire service discovery.</summary>
    public HttpClient ApiClient
    {
        get
        {
            SkipIfUnavailable();
            return field;
        }
        private set;
    } = null!;

    /// <summary>
    /// The connection string for the named AppHost resource — <c>raceintel</c> being the Postgres
    /// database the ingest API writes to.
    /// </summary>
    /// <remarks>
    /// The ingest API is write-only by design. There is a separate read API now, but it answers
    /// questions about sessions, laps and telemetry — not about whether resolving a driver twice
    /// left one row — and those storage invariants are what the assertions here are for. So they
    /// query the database directly. Exposing that here keeps the coupling to
    /// <see cref="DistributedApplication"/> in the fixture, where the rest of it already lives.
    /// </remarks>
    /// <param name="resourceName">The AppHost resource name, e.g. <c>raceintel</c>.</param>
    public ValueTask<string?> GetConnectionStringAsync(string resourceName, CancellationToken ct = default)
    {
        SkipIfUnavailable();
        return _app!.GetConnectionStringAsync(resourceName, ct);
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        try
        {
            // IsIntegrationTest must arrive via `args`, not a post-CreateAsync Configuration write:
            // CreateAsync captures the builder as soon as AppHost.cs's own
            // DistributedApplication.CreateBuilder(args) call returns, but the rest of that
            // top-level script — including the isIntegrationTest config read that decides whether
            // Postgres gets WithDataVolume() — keeps running concurrently with no ordering
            // guarantee against a Configuration write made here afterwards. A late write was
            // silently losing that race, so the test's Postgres container kept attaching the real
            // dev data volume (and its incompatible password) instead of a throwaway one.
            var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.RaceIntelligence_AppHost>(
                args: ["--RaceIntelligence:IsIntegrationTest=true"]);
            // Every secret parameter needs a value here, or the AppHost saves a generated one on this machine.
            appHost.Configuration["Parameters:collector-key"] = ApiKey;
            appHost.Configuration["Parameters:postgres-password"] = Guid.NewGuid().ToString("N");
            appHost.Configuration["Parameters:identity-service-key"] = Guid.NewGuid().ToString("N");

            _app = await appHost.BuildAsync();
            await _app.StartAsync().WaitAsync(TimeSpan.FromMinutes(3));

            var notifications = _app.Services.GetRequiredService<ResourceNotificationService>();
            await notifications
                .WaitForResourceHealthyAsync("ingest-api")
                .WaitAsync(TimeSpan.FromMinutes(3))
                .ConfigureAwait(false);

            await notifications
                .WaitForResourceHealthyAsync("identity-api")
                .WaitAsync(TimeSpan.FromMinutes(3))
                .ConfigureAwait(false);

            // The "http" endpoint name is load-bearing. The launch profile Aspire starts ingest-api
            // with exposes both https://localhost:7038 and http://localhost:5047, and CreateHttpClient
            // with no endpoint name picks the https one. That works on a developer machine only
            // because `dotnet dev-certs https --trust` has been run there; on a CI runner the ASP.NET
            // Core development certificate is a self-signed root nothing trusts, so every request
            // fails with AuthenticationException "UntrustedRoot" and the whole suite reports red for
            // a reason that has nothing to do with the code under test.
            //
            // Naming the http endpoint takes TLS out of the picture entirely rather than teaching CI
            // to trust a dev cert. Nothing is lost: these tests assert API behaviour (status codes,
            // validation, duplicate handling), the app registers no HTTPS redirection or HSTS
            // middleware, and transport security in production is the reverse proxy's job, not
            // Kestrel's dev certificate.
            ApiClient = _app.CreateHttpClient("ingest-api", "http");
        }
        catch (Exception ex) when (ContainerRuntime.IsMissing())
        {
            _skipReason = $"Docker is not running: {ex.Message}";
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SkipIfUnavailable() => Assert.SkipUnless(_skipReason is null, _skipReason ?? "");
}

/// <summary>xunit collection wiring a single shared <see cref="AspireAppFixture"/> across all tests in this assembly.</summary>
[CollectionDefinition(Name)]
public sealed class AspireAppCollection : ICollectionFixture<AspireAppFixture>
{
    /// <summary>The collection name test classes reference via <c>[Collection(AspireAppCollection.Name)]</c>.</summary>
    public const string Name = "AspireApp";
}
