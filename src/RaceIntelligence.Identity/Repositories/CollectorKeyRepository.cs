using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Repositories;

/// <summary>Collector keys and the simulators their owners may upload from. Callers save.</summary>
public sealed class CollectorKeyRepository(IdentityDbContext db)
{
    public CollectorKey Add(Guid personId, string label, byte[] digest, DateTimeOffset now)
    {
        var key = new CollectorKey
        {
            Id = Guid.CreateVersion7(),
            PersonId = personId,
            Label = label,
            Digest = digest,
            CreatedAt = now,
        };

        db.CollectorKeys.Add(key);
        return key;
    }

    public async Task<CollectorKey?> FindAsync(Guid personId, Guid keyId, CancellationToken ct = default) =>
        await db.CollectorKeys
            .FirstOrDefaultAsync(k => k.Id == keyId && k.PersonId == personId, ct)
            .ConfigureAwait(false);

    /// <summary>
    /// The key with this digest and everything known about its owner, or <see langword="null"/> if
    /// it was never issued or has been revoked.
    /// </summary>
    public async Task<CollectorKey?> FindActiveAsync(byte[] digest, CancellationToken ct = default) =>
        await db.CollectorKeys
            .AsNoTracking()
            .AsSplitQuery()
            .Include(k => k.Person!.Aliases)
            .Include(k => k.Person!.UploadPermissions)
            .FirstOrDefaultAsync(k => k.Digest == digest && k.RevokedAt == null, ct)
            .ConfigureAwait(false);

    public async Task SetUploadPermissionAsync(
        Guid personId, string simKey, bool allowed, DateTimeOffset now, CancellationToken ct = default)
    {
        var existing = await db.UploadPermissions
            .FirstOrDefaultAsync(u => u.PersonId == personId && u.SimKey == simKey, ct)
            .ConfigureAwait(false);

        if (allowed && existing is null)
        {
            db.UploadPermissions.Add(new UploadPermission { PersonId = personId, SimKey = simKey, CreatedAt = now });
        }
        else if (!allowed && existing is not null)
        {
            db.UploadPermissions.Remove(existing);
        }
    }
}
