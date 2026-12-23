using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Features.GetAccount;

internal static class GetAccountEndpoint
{
    internal static void MapGetAccount(this RouteGroupBuilder group) => group.MapGet("/account", GetAccountAsync);

    /// <summary>What the portal should show first: its content, the login form or the setup form.</summary>
    private static async Task<IResult> GetAccountAsync(ClaimsPrincipal user, UserManager<Admin> admins, CancellationToken ct) =>
        user.Identity is { IsAuthenticated: true, Name: { } name }
            ? Results.Ok(new AccountResponse(name, NeedsSetup: false))
            : Results.Ok(new AccountResponse(null, NeedsSetup: !await admins.Users.AnyAsync(ct).ConfigureAwait(false)));
}
