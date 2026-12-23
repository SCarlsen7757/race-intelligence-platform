using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api;

/// <summary>
/// A driver with a known key, so a collector on a developer's machine works before anyone has
/// opened the admin portal. Only ever used in Development.
/// </summary>
internal static class DevelopmentCollector
{
    private const string SettingName = "Identity:DevelopmentKey";

    public static async Task CreateAsync(IServiceProvider services, IConfiguration configuration)
    {
        if (configuration[SettingName] is not { Length: > 0 } key)
        {
            return;
        }

        var db = services.GetRequiredService<IdentityDbContext>();
        var digest = CollectorKeyFormat.Digest(key);
        if (await db.CollectorKeys.AnyAsync(k => k.Digest == digest).ConfigureAwait(false))
        {
            return;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var keys = services.GetRequiredService<CollectorKeyRepository>();
        var person = services.GetRequiredService<PersonRepository>().Add("Development", now);
        keys.Add(person.Id, "AppHost", digest, now);
        foreach (var sim in configuration.GetSection("Identity:Sims").GetChildren())
        {
            await keys.SetUploadPermissionAsync(person.Id, sim.Key.ToLowerInvariant(), allowed: true, now).ConfigureAwait(false);
        }

        await db.SaveChangesAsync().ConfigureAwait(false);
    }
}
