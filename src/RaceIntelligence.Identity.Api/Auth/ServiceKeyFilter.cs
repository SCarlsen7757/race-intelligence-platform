using System.Security.Cryptography;
using System.Text;
using RaceIntelligence.Identity.Client;

namespace RaceIntelligence.Identity.Api.Auth;

/// <summary>
/// Lets the ingest APIs and the live hub look up collector keys, and nothing else. An admin's login
/// does not open these endpoints, and this key does not open the admin's.
/// </summary>
internal sealed class ServiceKeyFilter(IConfiguration configuration) : IEndpointFilter
{
    public const string HeaderName = CollectorKeysRegistration.ServiceKeyHeader;

    public const string SettingName = "Identity:ServiceKey";

    private readonly byte[] _expected = Digest(configuration[SettingName]!);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var presented = context.HttpContext.Request.Headers[HeaderName].ToString();

        // Both sides are hashed first because the comparison takes constant time only for equal lengths.
        return CryptographicOperations.FixedTimeEquals(_expected, Digest(presented))
            ? await next(context).ConfigureAwait(false)
            : Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Missing or invalid service key.");
    }

    private static byte[] Digest(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
