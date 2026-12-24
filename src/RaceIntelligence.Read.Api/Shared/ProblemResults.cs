namespace RaceIntelligence.Read.Api.Shared;

/// <summary>Shared RFC 7807 <see cref="ProblemDetails"/> results for the read endpoints.</summary>
internal static class ProblemResults
{
    /// <summary>404: no recording exists with the given id.</summary>
    public static IResult RecordingNotFound(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Recording not found",
        detail: $"No recording with id '{id}'.");

    /// <summary>404: no session exists with the given id.</summary>
    public static IResult SessionNotFound(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Session not found",
        detail: $"No session with id '{id}'.");

    /// <summary>400: a query value was outside what the endpoint accepts.</summary>
    public static IResult InvalidQuery(string parameter, string reason) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Invalid query parameter",
        detail: $"'{parameter}' {reason}");
}
