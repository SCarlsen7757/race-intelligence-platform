using System.Security.Claims;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.IssueKey;

internal static class IssueKeyEndpoint
{
    internal static void MapIssueKey(this RouteGroupBuilder group) => group.MapPost("/people/{id:guid}/keys", IssueKeyAsync);

    /// <summary>Makes a key and returns it. This is the only time it can be read.</summary>
    private static async Task<IResult> IssueKeyAsync(
        Guid id,
        IssueKeyRequest request,
        ClaimsPrincipal user,
        PersonRepository people,
        CollectorKeyRepository keys,
        IdentityDbContext db,
        TimeProvider clock,
        ILogger<IssueKeyRequest> logger,
        CancellationToken ct)
    {
        var label = request.Label?.Trim();
        if (string.IsNullOrEmpty(label))
        {
            return ProblemResults.Required(nameof(request.Label));
        }

        if (await people.FindAsync(id, ct).ConfigureAwait(false) is not { } person)
        {
            return ProblemResults.PersonNotFound(id);
        }

        var secret = CollectorKeyFormat.Create();
        var key = keys.Add(id, label, CollectorKeyFormat.Digest(secret), clock.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        logger.LogInformation(
            "{Admin} issued the key {Label} ({KeyId}) to {Person}.", user.Identity?.Name, label, key.Id, person.DisplayName);
        return Results.Ok(new IssuedKeyResponse(PersonMapping.ToResponse(key), secret));
    }
}

/// <param name="Label">Which computer or purpose the key is for.</param>
public sealed record IssueKeyRequest(string? Label);

/// <param name="Key">The key as it is listed from now on.</param>
/// <param name="Secret">What the collector presents. Not stored, so it cannot be shown again.</param>
public sealed record IssuedKeyResponse(KeyResponse Key, string Secret);
