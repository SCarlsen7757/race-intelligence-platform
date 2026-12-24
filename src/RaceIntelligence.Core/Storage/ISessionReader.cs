namespace RaceIntelligence.Core.Storage;

/// <summary>Reads what everybody in a session has in common.</summary>
public interface ISessionReader
{
    /// <summary>
    /// The id of the session, or null when there is none. It is another one than was asked for when that session has
    /// become one with somebody else's.
    /// </summary>
    Task<Guid?> FindIdAsync(Guid id, CancellationToken ct);
}
