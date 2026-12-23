namespace RaceIntelligence.Identity.Client;

public sealed record KeyAllowed(CollectorOwner Owner);

/// <summary>There is no such key, or it was revoked.</summary>
public sealed record KeyRefused;

/// <summary>
/// The identity service could not be asked. Never treat this as a refusal: a collector gives a
/// session up when it is refused, and only waits when it is told to try again.
/// </summary>
public sealed record KeyCheckUnavailable;

public union KeyCheck(KeyAllowed, KeyRefused, KeyCheckUnavailable);

public interface ICollectorKeys
{
    /// <summary>Finds out whose key this is. A missing key is refused.</summary>
    ValueTask<KeyCheck> CheckAsync(string? key, CancellationToken ct);
}
