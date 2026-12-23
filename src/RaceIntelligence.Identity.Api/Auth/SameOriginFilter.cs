namespace RaceIntelligence.Identity.Api.Auth;

/// <summary>Refuses a change that another website asked the admin's browser to make.</summary>
/// <remarks>
/// The cookie's SameSite setting does not cover this alone: every port on one host counts as the
/// same site, and the dashboards usually run on the same host as the portal.
/// </remarks>
internal sealed class SameOriginFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);

        var request = context.HttpContext.Request;
        return HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || IsSameOrigin(request)
            ? next(context)
            : ValueTask.FromResult<object?>(Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Refused, because the request came from another site."));
    }

    // A browser sets both headers itself and no page can change them. It leaves out Sec-Fetch-Site
    // on plain HTTP to anything but localhost.
    private static bool IsSameOrigin(HttpRequest request) =>
        request.Headers["Sec-Fetch-Site"].ToString() is { Length: > 0 } site
            ? site == "same-origin"
            : Uri.TryCreate(request.Headers.Origin, UriKind.Absolute, out var origin)
                && string.Equals(origin.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
}
