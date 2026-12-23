using System.Text.Json.Serialization;

namespace RaceIntelligence.Identity.Client;

/// <param name="Digest">From <see cref="CollectorKeyFormat.Digest"/>. The key itself is never sent on.</param>
public sealed record ResolveKeyRequest(byte[] Digest);

/// <summary>
/// The answer for any digest. A key that is unknown or revoked is an ordinary answer rather than an
/// error status, so a caller cannot mistake a problem between the two services for a refused key.
/// </summary>
public sealed record ResolveKeyResponse
{
    /// <summary>False if the key was never issued or has been revoked.</summary>
    [JsonRequired]
    public required bool Accepted { get; init; }

    /// <summary>Set whenever <see cref="Accepted"/> is true.</summary>
    public CollectorOwner? Owner { get; init; }
}

/// <summary>The driver behind a collector key.</summary>
/// <param name="PersonId">The driver's id, the same for all their keys and simulators.</param>
/// <param name="KeyId">The key that was presented.</param>
/// <param name="Name">The driver's name in the portal.</param>
/// <param name="KeyLabel">What the key is for, such as the computer it is used on.</param>
/// <param name="UploadSims">The simulators this driver may upload from, by game key.</param>
/// <param name="Accounts">The simulator accounts known to be this driver's.</param>
public sealed record CollectorOwner(
    Guid PersonId,
    Guid KeyId,
    string Name,
    string KeyLabel,
    IReadOnlyList<string> UploadSims,
    IReadOnlyList<SimAccount> Accounts)
{
    public bool MayUpload(string? simKey) => UploadSims.Contains(simKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a simulator account is known not to be this driver's. That takes a reported account
    /// and at least one linked one. Without either there is nothing to compare.
    /// </summary>
    public bool IsOtherAccount(string simKey, string? simDriverId)
    {
        var linked = Accounts.Where(account => string.Equals(account.SimKey, simKey, StringComparison.OrdinalIgnoreCase)).ToList();
        return !string.IsNullOrEmpty(simDriverId) && linked.Count > 0 && linked.All(account => account.SimDriverId != simDriverId);
    }
}

public sealed record SimAccount(string SimKey, string SimDriverId);
