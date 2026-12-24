using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Auth;

/// <summary>
/// A driver whose key is chosen beforehand, so that a collector works before anyone has opened the admin
/// portal. For development, and for a server that shows simulated races.
/// </summary>
internal static class KnownKey
{
    /// <summary>
    /// <c>dotnet RaceIntelligence.Identity.Api.dll add-known-key &lt;driver&gt;</c>, with the key in
    /// <see cref="SettingName"/>. An argument would leave it in the shell's history.
    /// </summary>
    public const string CommandName = "add-known-key";

    public const string SettingName = "Identity:KnownKey";

    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, string driver, TextWriter output)
    {
        await using var scope = services.CreateAsyncScope();
        if (scope.ServiceProvider.GetRequiredService<IConfiguration>()[SettingName] is not { Length: > 0 })
        {
            await output.WriteLineAsync($"'{SettingName}' is not configured.").ConfigureAwait(false);
            return 1;
        }

        var added = await AddAsync(scope.ServiceProvider, driver).ConfigureAwait(false);
        await output.WriteLineAsync(added ? $"{driver} can upload now." : "That key is there already.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Adds the driver, who may upload from every game. Nothing changes if the key is there already, also when it was revoked.</summary>
    public static async Task<bool> AddAsync(IServiceProvider services, string driver)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        if (configuration[SettingName] is not { Length: > 0 } key)
        {
            return false;
        }

        var db = services.GetRequiredService<IdentityDbContext>();
        var digest = CollectorKeyFormat.Digest(key);
        if (await db.CollectorKeys.AnyAsync(k => k.Digest == digest).ConfigureAwait(false))
        {
            return false;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var keys = services.GetRequiredService<CollectorKeyRepository>();
        var person = services.GetRequiredService<PersonRepository>().Add(driver, now);
        keys.Add(person.Id, "Known beforehand", digest, now);
        foreach (var sim in configuration.GetSection("Identity:Sims").GetChildren())
        {
            await keys.SetUploadPermissionAsync(person.Id, sim.Key.ToLowerInvariant(), allowed: true, now).ConfigureAwait(false);
        }

        try
        {
            await db.SaveChangesAsync().ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            // Somebody else may have added it meanwhile.
            if (await db.CollectorKeys.AnyAsync(k => k.Digest == digest).ConfigureAwait(false))
            {
                return false;
            }

            throw;
        }
    }
}
