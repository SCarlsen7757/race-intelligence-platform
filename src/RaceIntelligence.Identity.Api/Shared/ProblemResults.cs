namespace RaceIntelligence.Identity.Api.Shared;

/// <summary>Shared RFC 7807 <see cref="ProblemDetails"/> results for the registry's endpoints.</summary>
internal static class ProblemResults
{
    /// <summary>400: a required field was missing or blank.</summary>
    public static IResult Required(string field) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Missing required value",
        detail: $"'{field}' is required and cannot be empty.");

    /// <summary>404: no person exists with the given id.</summary>
    public static IResult PersonNotFound(Guid id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Person not found",
        detail: $"No person with id '{id}'.");
}
