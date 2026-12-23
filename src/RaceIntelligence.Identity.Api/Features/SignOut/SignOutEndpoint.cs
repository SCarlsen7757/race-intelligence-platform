using Microsoft.AspNetCore.Identity;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Features.SignOut;

internal static class SignOutEndpoint
{
    internal static void MapSignOut(this RouteGroupBuilder group) => group.MapPost("/sign-out", SignOutAsync);

    private static async Task<IResult> SignOutAsync(SignInManager<Admin> signIn)
    {
        await signIn.SignOutAsync().ConfigureAwait(false);
        return Results.NoContent();
    }
}
