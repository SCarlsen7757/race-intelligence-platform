using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Converters;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.Core.Mapping;

namespace RaceIntelligence.Persistence.Core.Repositories;

/// <summary>
/// Stores what every simulator's sessions have in common, resolving or creating the reference data
/// each one points at. A simulator's own <see cref="ISessionWriter"/> wraps this and adds its columns.
/// </summary>
/// <param name="db">The store to write to. The repositories below share it, and so its transaction.</param>
public sealed class SessionWriter(TelemetryDbContext db)
{
    private readonly GameVersionRepository _versions = new(db);
    private readonly DriverRepository _drivers = new(db);
    private readonly TrackRepository _tracks = new(db);
    private readonly CarRepository _cars = new(db);

    /// <inheritdoc cref="ISessionWriter.CreateAsync"/>
    /// <param name="session">The session to store.</param>
    /// <param name="schemaVersion">The telemetry schema version its samples conform to.</param>
    /// <param name="setSimColumns">Sets the simulator's own columns on the row before it is inserted.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <remarks>
    /// Each resolve-or-create below runs its own <c>SaveChanges</c>, so without the explicit
    /// transaction this method commits four to six times on the way to one logical insert. A failure
    /// after any of them left the already-committed reference rows behind — most visibly a driver
    /// row belonging to no session at all. Wrapping the sequence makes the whole thing land or none
    /// of it. The repositories' unique-violation retries still work inside it: EF Core takes a
    /// savepoint before each <c>SaveChanges</c> when a transaction is already open and rolls back to
    /// it on failure, so a caught conflict does not leave the transaction aborted.
    /// </remarks>
    public async Task<CreateSessionResult> CreateAsync(
        SessionInfo session,
        int schemaVersion,
        Action<EntityEntry<Session>> setSimColumns,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (CheckedSmallIntConverter.FindOutOfRange(nameof(session.SessionType), (int)session.SessionType) is { } outOfRange)
        {
            return outOfRange;
        }

        if (await db.Sessions.AsNoTracking().AnyAsync(s => s.Id == session.SessionId, ct).ConfigureAwait(false))
        {
            return new SessionAlreadyExists();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        var version = await _versions.ResolveOrCreateAsync(session.GameVersion, ct).ConfigureAwait(false);

        // The driver and car repositories decide for themselves whether there is anything to
        // resolve, and return null when neither an id nor a name was reported.
        var driver = await _drivers.ResolveOrCreateAsync(session.SimDriverId, session.PlayerName, ct).ConfigureAwait(false);

        var (_, layout) = await _tracks.ResolveOrCreateAsync(
            session.TrackName, session.LayoutName, session.LayoutLengthMeters ?? 0, ct).ConfigureAwait(false);

        // SimCarId is the identity; CarName is only the label shown for it.
        var car = await _cars.ResolveOrCreateCarAsync(
            session.SimCarId, session.CarName, session.ManufacturerName, session.CarClassName, ct).ConfigureAwait(false);

        setSimColumns(db.Sessions.Add(
            SessionMapper.ToEntity(session, version.Id, driver?.Id, layout.Id, car?.Id, schemaVersion)));
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return new SessionCreated();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Lost a race with a concurrent identical create for the same session id. The winner
            // resolved the same reference data on its way there, so discarding ours costs nothing
            // and keeps the "all or nothing" guarantee intact.
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            return new SessionAlreadyExists();
        }
    }

    /// <inheritdoc cref="ISessionWriter.UpdateAsync"/>
    public async Task<bool> UpdateAsync(Guid sessionId, SessionUpdate update, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(update);

        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            return false;
        }

        session.EndedAt = update.EndedAtUtc ?? session.EndedAt;

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return true;
    }
}
