using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Mapping;

namespace RaceIntelligence.Ingest.Api.Features.CreateRecording;

internal static class CreateRecordingEndpoint
{
    internal static void MapCreateRecording(this RouteGroupBuilder group) =>
        group.MapPost("/", CreateRecordingAsync);

    /// <summary>
    /// Stores a recording and the reference data it names. Idempotent on
    /// <see cref="RecordingCreateRequest.RecordingId"/>: a repeat call returns the same 200, because the
    /// usual reason for one is that the earlier response was lost.
    /// </summary>
    private static async Task<IResult> CreateRecordingAsync(
        RecordingCreateRequest request,
        IRecordingWriter recordings,
        IConfiguration configuration,
        HttpContext context,
        ILogger<RecordingCreateRequest> logger,
        CancellationToken ct)
    {
        if (!SchemaVersion.IsSupported(request.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(request.SchemaVersion);
        }

        // This database holds one simulator's telemetry and nothing else (ADR 0001), so a post from
        // another one is not a row to store — it is a misconfigured collector, and the only useful
        // thing to do with it is say so. Accepting it would put two simulators' cars and drivers in
        // a schema whose unique keys do not scope by game, which silently merges them.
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

        if (SimulatedSessions.IsSimulated(gameVersion.ConnectorVersion) && !configuration.AllowsSimulated())
        {
            return ProblemResults.SimulatedNotAccepted();
        }

        if (string.IsNullOrWhiteSpace(request.SimDriverId))
        {
            return ProblemResults.DriverMissing();
        }

        var session = RecordingContractMapper.ToSessionInfo(request);
        var driver = context.GetCollector();
        var uploader = new RecordingUploader(
            driver.PersonId, driver.IsOtherAccount(gameVersion.GameKey, session.SimDriverId));

        var result = await recordings.CreateAsync(session, request.SchemaVersion, uploader, ct).ConfigureAwait(false);
        if (result is RecordingCreated)
        {
            logger.LogInformation(
                "{Driver} started session {RecordingId} with the key {KeyLabel}. Driven with another account: {DriverMismatch}.",
                driver.Name, request.RecordingId, driver.KeyLabel, uploader.DriverMismatch);
        }

        return result switch
        {
            RecordingCreated or RecordingAlreadyExists => Results.Ok(new { Id = request.RecordingId }),
            RecordingOfAnotherUploader => ProblemResults.RecordingOfAnotherDriver(request.RecordingId),
            RecordingValueOutOfRange refused => ValueOutOfRange(refused),
            InvalidDetails invalid => ProblemResults.InvalidDetails(invalid.Message),
        };
    }

    /// <summary>400: a raw simulator code is outside the range storage can represent.</summary>
    private static IResult ValueOutOfRange(RecordingValueOutOfRange refused) => Results.Problem(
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
