using RaceIntelligence.Ingest.Contracts;

namespace RaceIntelligence.Ingest.Api.Shared;

/// <summary>Shared RFC 7807 <see cref="ProblemDetails"/> results reused across the recording and telemetry endpoints.</summary>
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

    /// <summary>400: a recording is of somebody, and a driver is known by the simulator's id only.</summary>
    public static IResult DriverMissing() => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Driver missing",
        detail: "'simDriverId' is required: the simulator's own id of the driver.");

    /// <summary>403: nobody has driven the session, and this server only stores real ones.</summary>
    public static IResult SimulatedNotAccepted() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Simulated session",
        detail: "This server does not store simulated sessions. A server for tests can allow them with 'Ingest:AllowSimulated'.");

    /// <summary>404: no recording exists with the given id.</summary>
    public static IResult RecordingNotFound(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Recording not found",
        detail: $"No recording with id '{id}'.");

    /// <summary>403: another driver made the recording, and only they may add to it.</summary>
    public static IResult RecordingOfAnotherDriver(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Recording of another driver",
        detail: $"Recording '{id}' was uploaded with another driver's key.");
}
