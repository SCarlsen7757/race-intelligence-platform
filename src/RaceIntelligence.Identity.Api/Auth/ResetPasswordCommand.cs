using Microsoft.AspNetCore.Identity;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Auth;

/// <summary>
/// <c>dotnet RaceIntelligence.Identity.Api.dll reset-password &lt;name&gt;</c>, for an admin who lost
/// their password. Being able to run it in the container is what proves they may.
/// </summary>
internal static class ResetPasswordCommand
{
    public const string Name = "reset-password";

    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, string userName, TextWriter output)
    {
        await using var scope = services.CreateAsyncScope();
        var admins = scope.ServiceProvider.GetRequiredService<UserManager<Admin>>();

        var admin = await admins.FindByNameAsync(userName).ConfigureAwait(false);
        if (admin is null)
        {
            await output.WriteLineAsync($"There is no admin named '{userName}'.").ConfigureAwait(false);
            return 1;
        }

        // Generated rather than taken as an argument, which would leave it in the shell's history.
        var password = CollectorKeyFormat.CreateSecret(15);
        admin.PasswordHash = admins.PasswordHasher.HashPassword(admin, password);
        admin.LockoutEnd = null;
        admin.AccessFailedCount = 0;

        // Saves the changes above too, and signs the admin out wherever they are signed in.
        var saved = await admins.UpdateSecurityStampAsync(admin).ConfigureAwait(false);
        if (!saved.Succeeded)
        {
            await output.WriteLineAsync(string.Join(' ', saved.Errors.Select(error => error.Description))).ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync($"New password for {admin.UserName}: {password}").ConfigureAwait(false);
        return 0;
    }
}
