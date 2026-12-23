namespace RaceIntelligence.Identity.Entities;

/// <summary>A credential a driver's collector uploads with.</summary>
public sealed class CollectorKey
{
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    public Person? Person { get; set; }

    /// <summary>Which computer or purpose the key is for, so the right one can be revoked.</summary>
    public required string Label { get; set; }

    /// <summary>
    /// SHA-256 of the key. The key itself is never stored. No salt is needed, because the key is
    /// 256 random bits rather than something a person chose.
    /// </summary>
    public required byte[] Digest { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Set once the key is no longer accepted. The row stays, so the portal can show it.</summary>
    public DateTimeOffset? RevokedAt { get; set; }
}
