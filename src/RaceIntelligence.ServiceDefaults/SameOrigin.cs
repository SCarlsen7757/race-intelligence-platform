using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Microsoft.Extensions.Hosting;

/// <summary>Tells the pages on this service's own address from those of other sites.</summary>
public static class SameOrigin
{
    /// <summary>
    /// Whether the <c>Origin</c> header names the address that the request was sent to. A browser sets the header itself,
    /// and no page can change it. The scheme is left out, because a proxy in front may have changed it.
    /// </summary>
    public static bool IsFromOwnPage(this HttpRequest request) =>
        Uri.TryCreate(request.Headers.Origin, UriKind.Absolute, out var origin)
        && string.Equals(origin.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>Refuses what the page of another site asks for.</summary>
    /// <remarks>A program sends no <c>Origin</c>, and is let through. The header says nothing about it.</remarks>
    public static IApplicationBuilder UseOwnPagesOnly(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        if (context.Request.Headers.Origin.Count == 0 || context.Request.IsFromOwnPage())
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    });
}
