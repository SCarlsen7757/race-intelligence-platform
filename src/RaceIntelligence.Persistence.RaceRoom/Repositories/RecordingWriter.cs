using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.Persistence.RaceRoom.Mapping;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>
/// Stores a recording and its session, resolving or creating the reference data that they point at.
/// </summary>
/// <param name="db">The store to write to. The repositories below share it, and so its transaction.</param>
public sealed class RecordingWriter(RaceRoomDbContext db) : IRecordingWriter
{
    private readonly GameVersionRepository _versions = new(db);
    private readonly DriverRepository _drivers = new(db);
    private readonly TrackRepository _tracks = new(db);
    private readonly CarRepository _cars = new(db);

    /// <inheritdoc/>
    /// <remarks>
    /// Each resolve-or-create below runs its own <c>SaveChanges</c>, so without the explicit
    /// transaction this method commits four to six times on the way to one logical insert. A failure
    /// after any of them left the already-committed reference rows behind — most visibly a driver
    /// row belonging to no session at all. Wrapping the sequence makes the whole thing land or none
    /// of it. The repositories' unique-violation retries still work inside it: EF Core takes a
    /// savepoint before each <c>SaveChanges</c> when a transaction is already open and rolls back to
    /// it on failure, so a caught conflict does not leave the transaction aborted.
    /// </remarks>
    public async Task<CreateRecordingResult> CreateAsync(SessionInfo session, int schemaVersion, RecordingUploader uploader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);

        RaceRoomSessionDetails? details;
        try
        {
            details = RaceRoomDetails.FromJson<RaceRoomSessionDetails>(session.Details);
        }
        catch (JsonException ex)
        {
            return new InvalidDetails(ex.Message);
        }

        var refused = CheckedSmallIntConverter.FindOutOfRange(nameof(details.FuelUsageRate), details?.FuelUsageRate)
            ?? CheckedSmallIntConverter.FindOutOfRange(nameof(details.TyreWearRate), details?.TyreWearRate)
            ?? CheckedSmallIntConverter.FindOutOfRange(nameof(session.SessionType), (int)session.SessionType);
        if (refused is not null)
        {
            return refused;
        }

        // Everybody who can open the session can read this, so only what is known here is stored. An account id is not.
        session = session with { Details = details is null ? null : RaceRoomDetails.ToJson(details) };

        if (await FindUploaderAsync(session.RecordingId, ct).ConfigureAwait(false) is { } earlier)
        {
            return AlreadyStored(earlier, uploader);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        var version = await _versions.ResolveOrCreateAsync(session.GameVersion, ct).ConfigureAwait(false);

        var drivers = await _drivers.PutAsync(
            [new SeenDriver(session.SimDriverId, session.PlayerName ?? string.Empty, session.StartedAtUtc)], names: [], ct).ConfigureAwait(false);

        var (_, layout) = await _tracks.ResolveOrCreateAsync(session.TrackName, session.LayoutName, ct).ConfigureAwait(false);

        // SimCarId is the identity; CarName is only the label shown for it. Null when neither was reported.
        var car = await _cars.ResolveOrCreateCarAsync(
            session.SimCarId, session.CarName, session.ManufacturerName, session.CarClassName, ct).ConfigureAwait(false);

        var stored = RecordingMapper.ToSession(session, layout.Id);
        stored.FuelUsageRate = details?.FuelUsageRate;
        stored.TyreWearRate = details?.TyreWearRate;
        db.Sessions.Add(stored);
        var entry = RecordingMapper.ToEntry(session, drivers[session.SimDriverId]);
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

    /// <inheritdoc/>
    public Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct) =>
        db.Recordings.AsNoTracking()
            .Where(r => r.Id == recordingId)
            .Select(r => (Guid?)r.UploaderId)
            .FirstOrDefaultAsync(ct);

    private static CreateRecordingResult AlreadyStored(Guid storedBy, RecordingUploader uploader) =>
        storedBy == uploader.PersonId ? new RecordingAlreadyExists() : new RecordingOfAnotherUploader();

    /// <inheritdoc/>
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
