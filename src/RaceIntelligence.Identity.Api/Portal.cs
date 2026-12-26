using Microsoft.Net.Http.Headers;

namespace RaceIntelligence.Identity.Api;

/// <summary>Serves the admin portal's built files, which the image puts in <c>wwwroot</c>.</summary>
/// <remarks>From the API's own address, so the login cookie never has to leave it.</remarks>
internal static class Portal
{
    // Only what the build produces: its own scripts, styles and requests. Nothing may frame it.
    private const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; " +
        "form-action 'self'; base-uri 'none'; frame-ancestors 'none'; require-trusted-types-for 'script'; trusted-types 'none'";

    public static void UsePortal(this WebApplication app)
    {
        app.Use((context, next) =>
        {
            // At the last moment, because an answer to a mistake begins with removing every header.
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=(), payment=(), usb=()";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                return Task.CompletedTask;
            });

            // Answers hold names and, once, a new key. Neither belongs in a browser's cache.
            context.Response.Headers.CacheControl = "no-store";
            return next(context);
        });

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // The build puts a hash in these names, so a changed file is a new name.
            OnPrepareResponse = file => file.Context.Response.Headers[HeaderNames.CacheControl] =
                file.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
        });
    }
}
