namespace ImageCompressor.Extensions;

internal static class SpaExtensions
{
    /// <summary>
    /// SPA routing: any request that does not match a file or a server endpoint gets index.html.
    /// Use after <c>UseStaticFiles</c>.
    /// </summary>
    public static IApplicationBuilder UseSpaFallback(this IApplicationBuilder app) =>
        app.MapWhen(context => !context.Request.Path.StartsWithSegments("/api")
                               && !context.Request.Path.StartsWithSegments("/swagger")
                               && !context.Request.Path.StartsWithSegments("/hubs"), spa =>
        {
            spa.Run(async context =>
            {
                context.Response.StatusCode = 200;
                // SendFileAsync does not set it; without it browsers have to sniff the type.
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.SendFileAsync("wwwroot/index.html");
            });
        });
}
