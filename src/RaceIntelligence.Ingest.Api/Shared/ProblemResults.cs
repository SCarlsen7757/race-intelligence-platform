using RaceIntelligence.Ingest.Contracts;

namespace RaceIntelligence.Ingest.Api.Shared;

/// <summary>Shared RFC 7807 <see cref="ProblemDetails"/> results reused across the session and telemetry endpoints.</summary>
internal static class ProblemResults
{
    /// <summary>400: the request body declared a <see cref="SchemaVersion"/> this server does not understand.</summary>
    /// <remarks>Never silently coerced or best-effort interpreted — see <see cref="SchemaVersion"/>.</remarks>
    public static IResult SchemaVersionUnsupported(int received) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Unsupported schema version",
        detail: $"Schema version {received} is not supported. This server accepts schema version {SchemaVersion.Current}.");

    /// <summary>400: this simulator's storage could not read the details in the request.</summary>
    public static IResult InvalidDetails(string reason) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Invalid details",
        detail: $"'details' does not have the expected shape: {reason}");

    /// <summary>403: nobody has driven the session, and this server only stores real ones.</summary>
    public static IResult SimulatedNotAccepted() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Simulated session",
        detail: "This server does not store simulated sessions. A server for tests can allow them with 'Ingest:AllowSimulated'.");

    /// <summary>404: no session exists with the given id.</summary>
    public static IResult SessionNotFound(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Session not found",
        detail: $"No session with id '{id}'.");

    /// <summary>403: another driver uploaded the session, and only they may add to it.</summary>
    public static IResult SessionOfAnotherDriver(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Session of another driver",
        detail: $"Session '{id}' was uploaded with another driver's key.");
}
