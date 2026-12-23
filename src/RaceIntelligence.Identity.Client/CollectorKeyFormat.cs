using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace RaceIntelligence.Identity.Client;

/// <summary>How a collector key is made, and how it is compared without passing it around.</summary>
public static class CollectorKeyFormat
{
    /// <summary>The header a collector presents its key in.</summary>
    public const string HeaderName = "X-Api-Key";

    // Makes a leaked key recognisable, to a person and to a secret scanner.
    private const string Prefix = "rik_";

    public static string Create() => Prefix + CreateSecret(32);

    /// <summary>Random bytes as text that needs no escaping in a URL or an environment file.</summary>
    public static string CreateSecret(int bytes) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(bytes));

    public static byte[] Digest(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
