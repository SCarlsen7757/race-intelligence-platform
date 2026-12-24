using System.Security.Cryptography;
using System.Text;
using RaceIntelligence.Identity.Client;

namespace RaceIntelligence.Web.Features.PublishTelemetry;

/// <summary>A driver's collector. Its key is checked again while the connection is open.</summary>
public sealed record CollectorPass(string Key, CollectorOwner Owner);

/// <summary>A game's replay service. It may only open rooms that say that they are a replay.</summary>
public sealed record ReplayPass(string GameKey)
{
    /// <summary>The pass that a key gives, or null when it is not one of the replay keys.</summary>
    /// <param name="key">What the connection was opened with.</param>
    /// <param name="replayKeys">One per game. A game without replays has none, or an empty one.</param>
    public static ReplayPass? From(string key, IReadOnlyDictionary<string, string?> replayKeys)
    {
        var given = Encoding.UTF8.GetBytes(key);
        foreach (var (gameKey, replayKey) in replayKeys)
        {
            if (!string.IsNullOrWhiteSpace(replayKey)
                && CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(replayKey)))
            {
                return new ReplayPass(gameKey);
            }
        }

        return null;
    }
}

/// <summary>What a publisher was let in with.</summary>
public union PublisherPass(CollectorPass, ReplayPass);
