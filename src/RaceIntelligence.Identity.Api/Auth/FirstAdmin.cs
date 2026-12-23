using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Auth;

internal sealed record AdminCreated(Admin Admin);

internal sealed record AdminAlreadyExists;

internal sealed record WrongCode;

internal sealed record AdminRejected(IReadOnlyList<string> Reasons);

internal union CreateFirstAdminResult(AdminCreated, AdminAlreadyExists, WrongCode, AdminRejected);

/// <summary>
/// Lets whoever can read this service's log create the first admin. Without the code, the first
/// visitor to a new portal could claim it.
/// </summary>
internal sealed class FirstAdmin(IServiceScopeFactory scopes, ILogger<FirstAdmin> logger) : IDisposable
{
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private string? _code;

    /// <summary>Makes a code and writes it to the log, if there is no admin yet.</summary>
    public async Task AnnounceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<UserManager<Admin>>().Users.AnyAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        _code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        logger.LogWarning("There is no admin yet. Open the portal and create one with this code: {SetupCode}", _code);
    }

    public async Task<CreateFirstAdminResult> CreateAsync(string code, string userName, string password, CancellationToken ct)
    {
        // Two requests with the right code must not create two admins.
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var admins = scope.ServiceProvider.GetRequiredService<UserManager<Admin>>();

            if (_code is null || await admins.Users.AnyAsync(ct).ConfigureAwait(false))
            {
                return new AdminAlreadyExists();
            }

            if (!CryptographicOperations.FixedTimeEquals(Digest(_code), Digest(code.Trim().ToUpperInvariant())))
            {
                return new WrongCode();
            }

            var admin = new Admin { Id = Guid.CreateVersion7(), UserName = userName };
            var created = await admins.CreateAsync(admin, password).ConfigureAwait(false);
            if (!created.Succeeded)
            {
                return new AdminRejected([.. created.Errors.Select(error => error.Description)]);
            }

            _code = null;
            logger.LogInformation("Created the first admin, {Admin}.", userName);
            return new AdminCreated(admin);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public void Dispose() => _oneAtATime.Dispose();

    private static byte[] Digest(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
