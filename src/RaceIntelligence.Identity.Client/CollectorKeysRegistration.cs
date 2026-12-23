using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RaceIntelligence.Identity.Client;

/// <summary>Where the identity service is, from the <c>Identity</c> section.</summary>
public sealed class IdentityServiceOptions
{
    public const string SectionName = "Identity";

    [Required(ErrorMessage = "Identity:BaseUrl must be the address of the identity service.")]
    [Url(ErrorMessage = "Identity:BaseUrl must be a complete http or https address.")]
    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>The same value as the identity service's own <c>Identity:ServiceKey</c>.</summary>
    [Required(ErrorMessage = "Identity:ServiceKey must be the same key as the identity service has.")]
    public string ServiceKey { get; init; } = string.Empty;
}

public static class CollectorKeysRegistration
{
    public const string ServiceKeyHeader = "X-Service-Key";

    public static IServiceCollection AddCollectorKeys(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<IdentityServiceOptions>()
            .Bind(configuration.GetSection(IdentityServiceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICollectorKeys>(provider => new CollectorKeys(
            CreateClient(provider.GetRequiredService<IOptions<IdentityServiceOptions>>().Value),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<CollectorKeys>>()));
        return services;
    }

    // Not from IHttpClientFactory. ServiceDefaults gives its clients retries that can take half a
    // minute, and a collector is waiting for this answer.
    private static HttpClient CreateClient(IdentityServiceOptions options)
    {
        var handler = new SocketsHttpHandler
        {
            // The service key must not follow a redirect to another address.
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + '/'),
            Timeout = TimeSpan.FromSeconds(3),
        };
        client.DefaultRequestHeaders.Add(ServiceKeyHeader, options.ServiceKey);
        return client;
    }
}
