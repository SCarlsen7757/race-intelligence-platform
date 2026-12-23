using System.Text.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Mapping;

namespace RaceIntelligence.Ingest.Api.Features.CreateSession;

internal static class CreateSessionEndpoint
{
    internal static void MapCreateSession(this RouteGroupBuilder group) =>
        group.MapPost("/", CreateSessionAsync);

    /// <summary>
    /// Stores a session and the reference data it names. Idempotent on
    /// <see cref="SessionCreateRequest.SessionId"/>: a repeat call returns the same 200, because the
    /// usual reason for one is that the earlier response was lost.
    /// </summary>
    private static async Task<IResult> CreateSessionAsync(
        SessionCreateRequest request,
        ISessionWriter sessions,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!SchemaVersion.IsSupported(request.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(request.SchemaVersion);
        }

        // This database holds one simulator's telemetry and nothing else (ADR 0001), so a post from
        // another one is not a row to store — it is a misconfigured collector, and the only useful
        // thing to do with it is say so. Accepting it would put two simulators' cars and drivers in
        // a schema whose unique keys no longer scope by game, which silently merges them.
        var expectedGameKey = configuration["Ingest:GameKey"];
        var gameVersion = request.GameVersion;

        // Case-insensitive because a game key is a lowercase convention rather than a constraint,
        // and refusing a session over the capitalisation of "RaceRoom" would be a check that costs
        // more than the mistake it catches.
        if (gameVersion is null
            || !string.Equals(expectedGameKey, gameVersion.GameKey, StringComparison.OrdinalIgnoreCase))
        {
            return WrongSimulator(expectedGameKey, gameVersion?.GameKey);
        }

        // ExtrasJson is raw client-supplied text, so parsing it is a client error when it fails, not
        // a server one.
        SessionInfo session;
        try
        {
            session = SessionContractMapper.ToSessionInfo(request);
        }
        catch (JsonException ex)
        {
            return ProblemResults.MalformedJson(nameof(SessionCreateRequest.ExtrasJson), ex.Message);
        }

        var result = await sessions.CreateAsync(session, request.SchemaVersion, ct).ConfigureAwait(false);
        return result switch
        {
            SessionCreated or SessionAlreadyExists => Results.Ok(new { Id = request.SessionId }),
            SessionValueOutOfRange refused => ValueOutOfRange(refused),
        };
    }

    /// <summary>400: a raw simulator code is outside the range storage can represent.</summary>
    private static IResult ValueOutOfRange(SessionValueOutOfRange refused) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Value out of range",
        detail: $"'{refused.Field}' was {refused.Value}, which is outside the supported range {refused.Minimum} to {refused.Maximum}.");

    /// <summary>
    /// 400: the session was produced by a simulator this database does not hold.
    /// </summary>
    /// <remarks>
    /// Storage is one database per simulator, so an ingest API serves exactly one and a post from
    /// another is a misconfigured collector rather than data. Both keys are named because the useful
    /// question is which end is wrong, and the answer is never obvious from one of them.
    /// </remarks>
    private static IResult WrongSimulator(string? expected, string? claimed) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Wrong simulator for this ingest API",
        detail: expected is null or ""
            ? "This ingest API has no simulator configured, so it cannot accept telemetry. Set 'Ingest:GameKey'."
            : $"This ingest API stores '{expected}'. The session claims '{claimed ?? "(none)"}'.");
}
