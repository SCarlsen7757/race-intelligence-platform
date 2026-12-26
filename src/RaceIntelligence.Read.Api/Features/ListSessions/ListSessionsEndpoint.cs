using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.ListSessions;

internal static class ListSessionsEndpoint
{
    internal static void MapListSessions(this RouteGroupBuilder group) =>
        group.MapGet("/", ListSessionsAsync);

    /// <summary>Default page size when the caller does not ask for one.</summary>
    /// <remarks>The 25 that <c>docs/queries/session-overview.sql</c> settled on, which is about a screen.</remarks>
    private const int DefaultLimit = 25;

    /// <summary>Largest page this endpoint will serve.</summary>
    private const int MaxLimit = 200;

    private static async Task<IResult> ListSessionsAsync(
        ISessionReader sessions,
        CancellationToken ct,
        int? limit = null,
        DateTimeOffset? before = null,
        Guid? beforeId = null,
        string? layoutId = null)
    {
        if (limit is { } requested && (requested < 1 || requested > MaxLimit))
        {
            return ProblemResults.InvalidQuery("limit", $"must be between 1 and {MaxLimit}.");
        }

        if (beforeId.HasValue && !before.HasValue)
        {
            return ProblemResults.InvalidQuery("beforeId", "requires a before timestamp.");
        }

        SessionCursor? cursor = before is { } time ? new(time.ToUniversalTime(), beforeId) : null;
        int take = limit ?? DefaultLimit;
        var rows = await sessions.ListAsync(take + 1, cursor, layoutId, ct).ConfigureAwait(false);
        var last = rows.Count > take ? rows[take - 1] : null;

        return Results.Ok(new SessionPageResponse(
            [.. rows.Take(take).Select(session => session.ToResponse())], last?.StartedAtUtc, last?.SessionId));
    }
}
