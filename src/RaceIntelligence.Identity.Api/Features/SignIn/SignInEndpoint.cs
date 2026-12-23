using Microsoft.AspNetCore.Identity;
using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Features.SignIn;

internal static class SignInEndpoint
{
    private static readonly string NobodysPasswordHash = new PasswordHasher<Admin>().HashPassword(new Admin(), "nobody");

    internal static void MapSignIn(this RouteGroupBuilder group) =>
        group.MapPost("/sign-in", SignInAsync).RequireRateLimiting(AdminAuthentication.CredentialsPolicy);

    private static async Task<IResult> SignInAsync(SignInRequest request, SignInManager<Admin> signIn, ILogger<SignInRequest> logger)
    {
        var userName = request.UserName?.Trim() ?? string.Empty;
        var password = request.Password ?? string.Empty;

        var admin = await signIn.UserManager.FindByNameAsync(userName).ConfigureAwait(false);
        if (admin is null)
        {
            // Costs what checking a real password costs, so the time taken does not say which names exist.
            signIn.UserManager.PasswordHasher.VerifyHashedPassword(new Admin(), NobodysPasswordHash, password);
            return Refused();
        }

        var result = await signIn.PasswordSignInAsync(admin, password, isPersistent: false, lockoutOnFailure: true).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            logger.LogWarning("Failed login for {Admin}. Locked out: {LockedOut}.", admin.UserName, result.IsLockedOut);
            return Refused();
        }

        return Results.Ok(new AccountResponse(admin.UserName, NeedsSetup: false));
    }

    // One answer for every reason, because each distinct one would tell a stranger something.
    private static IResult Refused() => Results.Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Could not sign in",
        detail: "The name or password is wrong, or there were too many attempts. After five wrong passwords, wait five minutes.");
}

public sealed record SignInRequest(string? UserName, string? Password);
