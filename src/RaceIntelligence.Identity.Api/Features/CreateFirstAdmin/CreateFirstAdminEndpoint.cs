using Microsoft.AspNetCore.Identity;
using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Api.Features.CreateFirstAdmin;

internal static class CreateFirstAdminEndpoint
{
    internal static void MapCreateFirstAdmin(this RouteGroupBuilder group) =>
        group.MapPost("/setup", CreateFirstAdminAsync).RequireRateLimiting(AdminAuthentication.CredentialsPolicy);

    private static async Task<IResult> CreateFirstAdminAsync(
        CreateFirstAdminRequest request,
        FirstAdmin firstAdmin,
        SignInManager<Admin> signIn,
        CancellationToken ct)
    {
        var userName = request.UserName?.Trim();
        if (string.IsNullOrEmpty(userName))
        {
            return ProblemResults.Required(nameof(request.UserName));
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            return ProblemResults.Required(nameof(request.Password));
        }

        var result = await firstAdmin.CreateAsync(request.Code ?? string.Empty, userName, request.Password, ct).ConfigureAwait(false);
        if (result is AdminCreated created)
        {
            await signIn.SignInAsync(created.Admin, isPersistent: false).ConfigureAwait(false);
        }

        return result switch
        {
            AdminCreated => Results.Ok(new AccountResponse(userName, NeedsSetup: false)),
            AdminAlreadyExists => Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "An admin already exists"),
            WrongCode => Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Wrong setup code",
                detail: "The code is in this service's log. It changes every time the service starts."),
            AdminRejected rejected => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Name or password not accepted",
                detail: string.Join(' ', rejected.Reasons)),
        };
    }
}

public sealed record CreateFirstAdminRequest(string? Code, string? UserName, string? Password);
