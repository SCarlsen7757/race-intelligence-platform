using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>
/// Finds or adds rows of <c>game_versions</c> from a Core
/// <see cref="GameVersionIdentity"/>.
/// </summary>
/// <remarks>
/// There is no <c>games</c> table: the database is the simulator (ADR 0001), so a reference table
/// naming which one would have exactly one row and answer a question nobody in this schema can ask.
/// <para>
/// <b>The version still matters.</b> The simulator build, the telemetry API version and our own
/// connector version are what keep a row from 2026 interpretable in 2030, and a sim update that
/// silently redefines a field is exactly what they exist to catch.
/// </para>
/// <para>
/// Calling <see cref="ResolveOrCreateAsync"/> twice with an identical
/// <see cref="GameVersionIdentity"/> returns the same row both times. Changing any component —
/// <see cref="GameVersionIdentity.ConnectorVersion"/> most often — yields a new row, per the unique
/// constraint on <c>(game_version, api_version_major, api_version_minor, connector_version)</c>.
/// </para>
/// </remarks>
/// <param name="db">The context to resolve/create through.</param>
public sealed class GameVersionRepository(RaceRoomDbContext db)
{
    /// <summary>
    /// Resolves the <see cref="GameVersion"/> row for <paramref name="identity"/>, creating it if
    /// this combination has not been seen before.
    /// </summary>
    /// <remarks>
    /// <see cref="GameVersionIdentity.Game"/> is deliberately not read here. Which simulator a post
    /// belongs to is settled before this point — the ingest API checks it against the simulator it
    /// is configured for and refuses a mismatch — so by the time a version is being resolved there
    /// is nothing left to scope it by.
    /// </remarks>
    public async Task<GameVersion> ResolveOrCreateAsync(GameVersionIdentity identity, CancellationToken ct = default)
    {
        if (await FindAsync(identity, ct).ConfigureAwait(false) is { } known)
        {
            return known;
        }

        var added = new GameVersion
        {
            Id = Guid.CreateVersion7(),
            GameVersionText = identity.GameVersion,
            ApiVersionMajor = identity.ApiVersionMajor,
            ApiVersionMinor = identity.ApiVersionMinor,
            ConnectorVersion = identity.ConnectorVersion,
            FirstSeenAt = DateTimeOffset.UtcNow,
        };
        db.Add(added);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return added;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another upload was first. EF Core goes back to before the insert, so the transaction can go on.
            db.Entry(added).State = EntityState.Detached;
            return await FindAsync(identity, ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The game version could not be added because there is one, and that one can't be found.");
        }
    }

    private Task<GameVersion?> FindAsync(GameVersionIdentity identity, CancellationToken ct) =>
        db.GameVersions.FirstOrDefaultAsync(
            v => v.GameVersionText == identity.GameVersion
                && v.ApiVersionMajor == identity.ApiVersionMajor
                && v.ApiVersionMinor == identity.ApiVersionMinor
                && v.ConnectorVersion == identity.ConnectorVersion,
            ct);
}
