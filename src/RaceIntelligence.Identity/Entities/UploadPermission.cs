namespace RaceIntelligence.Identity.Entities;

/// <summary>Lets a driver upload and publish sessions from one simulator. No row means they may not.</summary>
public sealed class UploadPermission
{
    public Guid PersonId { get; set; }

    /// <summary>See <see cref="PersonSimAlias.SimKey"/>. Always lower case.</summary>
    public required string SimKey { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
