using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Identity;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.CreateAlias;

internal static class CreateAliasEndpoint
{
    internal static void MapCreateAlias(this RouteGroupBuilder group) =>
        group.MapPost("/people/{id:guid}/aliases", CreateAliasAsync);

    private static async Task<IResult> CreateAliasAsync(
        Guid id,
        CreateAliasRequest request,
        PersonRepository people,
        IdentityDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        var simKey = request.SimKey?.Trim();
        var simDriverId = request.SimDriverId?.Trim();

        if (string.IsNullOrEmpty(simKey))
        {
            return ProblemResults.Required(nameof(request.SimKey));
        }

        if (string.IsNullOrEmpty(simDriverId))
        {
            return ProblemResults.Required(nameof(request.SimDriverId));
        }

        // Checked before the insert so an unknown person is a 404 rather than a foreign-key error
        // surfacing as a 500. The claim's own uniqueness is left to the database — see below.
        if (await people.FindAsync(id, ct).ConfigureAwait(false) is null)
        {
            return ProblemResults.PersonNotFound(id);
        }

        people.AddAlias(id, simKey, simDriverId, clock.GetUtcNow());

        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Someone already claims this simulator identity. Reported rather than reassigned: the
            // earlier assertion is a human's and outranks this one until they release it.
            return AliasAlreadyClaimed(simKey, simDriverId);
        }

        var person = await people.FindAsync(id, ct).ConfigureAwait(false);
        return person is null ? ProblemResults.PersonNotFound(id) : Results.Ok(PersonMapping.ToResponse(person));
    }

    /// <summary>
    /// 409: that simulator identity already belongs to someone.
    /// </summary>
    /// <remarks>
    /// A conflict rather than an overwrite, and deliberately so. One simulator identity belongs to
    /// at most one person, and silently reassigning it would rewrite a human's earlier assertion on
    /// the strength of a later one — with no record that it happened. Releasing the existing claim
    /// is an explicit act.
    /// </remarks>
    private static IResult AliasAlreadyClaimed(string simKey, string simDriverId) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Simulator identity already claimed",
        detail: $"'{simDriverId}' in '{simKey}' is already claimed by another person. Release that claim first.");
}

/// <summary>What a caller sends to claim one simulator identity for a person.</summary>
/// <param name="SimKey">Which simulator issued the id — the same game key the collector uses.</param>
/// <param name="SimDriverId">The simulator's own id for the driver, exactly as it reports it.</param>
public sealed record CreateAliasRequest(string? SimKey, string? SimDriverId);
