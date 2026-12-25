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
/// each one points at. A simulator's own <see cref="IRecordingWriter"/> wraps this and adds its columns.
/// </summary>
/// <param name="db">The store to write to. The repositories below share it, and so its transaction.</param>
public sealed class RecordingWriter(TelemetryDbContext db)
{
    private readonly GameVersionRepository _versions = new(db);
    private readonly DriverRepository _drivers = new(db);
    private readonly TrackRepository _tracks = new(db);
    private readonly CarRepository _cars = new(db);

    /// <inheritdoc cref="IRecordingWriter.CreateAsync"/>
    /// <param name="session">What was recorded.</param>
    /// <param name="schemaVersion">The telemetry schema version its samples conform to.</param>
    /// <param name="uploader">Who the recording belongs to from now on.</param>
    /// <param name="setSimColumns">Sets the simulator's own columns on the session before it is inserted.</param>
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
    public async Task<CreateRecordingResult> CreateAsync(
        SessionInfo session,
        int schemaVersion,
        RecordingUploader uploader,
        Action<EntityEntry<Session>> setSimColumns,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (CheckedSmallIntConverter.FindOutOfRange(nameof(session.SessionType), (int)session.SessionType) is { } outOfRange)
        {
            return outOfRange;
        }

        if (await FindUploaderAsync(session.RecordingId, ct).ConfigureAwait(false) is { } earlier)
        {
            return AlreadyStored(earlier, uploader);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        var version = await _versions.ResolveOrCreateAsync(session.GameVersion, ct).ConfigureAwait(false);

        var driverId = await FindDriverAsync(session, uploader.PersonId, ct).ConfigureAwait(false);

        var (_, layout) = await _tracks.ResolveOrCreateAsync(
            session.TrackName, session.LayoutName, session.LayoutLengthMeters ?? 0, ct).ConfigureAwait(false);

        // SimCarId is the identity; CarName is only the label shown for it. Null when neither was reported.
        var car = await _cars.ResolveOrCreateCarAsync(
            session.SimCarId, session.CarName, session.ManufacturerName, session.CarClassName, ct).ConfigureAwait(false);

        var stored = RecordingMapper.ToSession(session, layout.Id);
        setSimColumns(db.Sessions.Add(stored));
        var entry = RecordingMapper.ToEntry(session, driverId);
        db.Entry(entry).Property(TimingRepository.SessionId).CurrentValue = stored.Id;
        db.SessionEntries.Add(entry);
        db.RecordingEntries.Add(new RecordingEntry
        {
            RecordingId = session.RecordingId,
            RecordedNumber = SessionEntry.Own,
            SessionId = stored.Id,
            EntryNumber = entry.EntryNumber,
        });
        db.Recordings.Add(RecordingMapper.ToRecording(session, stored.Id, version.Id, car?.Id, schemaVersion, uploader));
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return new RecordingCreated();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another create for the same recording id was first. Usually it is the same one, sent
            // twice, but the id could also be somebody else's.
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            if (await FindUploaderAsync(session.RecordingId, ct).ConfigureAwait(false) is { } winner)
            {
                return AlreadyStored(winner, uploader);
            }

            throw;
        }
    }

    private async Task<Guid?> FindDriverAsync(SessionInfo session, Guid uploaderId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(session.SimDriverId))
        {
            return await _drivers.FindByNameAsync(uploaderId, session.PlayerName, session.StartedAtUtc, ct).ConfigureAwait(false);
        }

        var found = await _drivers.PutAsync([new SeenDriver(session.SimDriverId, session.PlayerName ?? string.Empty, session.StartedAtUtc)], ct)
            .ConfigureAwait(false);
        var driverId = found[session.SimDriverId];
        await _drivers.ClaimAsync(driverId, uploaderId, session.PlayerName, ct).ConfigureAwait(false);
        return driverId;
    }

    /// <inheritdoc cref="IRecordingWriter.FindUploaderAsync"/>
    public Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct) =>
        db.Recordings.AsNoTracking()
            .Where(r => r.Id == recordingId)
            .Select(r => (Guid?)r.UploaderId)
            .FirstOrDefaultAsync(ct);

    private static CreateRecordingResult AlreadyStored(Guid storedBy, RecordingUploader uploader) =>
        storedBy == uploader.PersonId ? new RecordingAlreadyExists() : new RecordingOfAnotherUploader();

    /// <inheritdoc cref="IRecordingWriter.UpdateAsync"/>
    public async Task<bool> UpdateAsync(Guid recordingId, RecordingUpdate update, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(update);

        var recording = await db.Recordings.FirstOrDefaultAsync(r => r.Id == recordingId, ct).ConfigureAwait(false);
        if (recording is null)
        {
            return false;
        }

        recording.EndedAt = update.EndedAtUtc ?? recording.EndedAt;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return true;
    }
}
