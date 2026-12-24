using Microsoft.AspNetCore.HostFiltering;

namespace ApplicationTracker;

public static class Server
{
    /// <summary>Connects the addresses of the API with the database. The caller starts the server.</summary>
    public static WebApplication Create(Database database, string url)
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseUrls(url);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        // Program.cs reports a failed start in one line, so the long version is not needed.
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting", LogLevel.None);

        // Another website can point its own domain at 127.0.0.1, but the Host header still names that domain.
        builder.Services.Configure<HostFilteringOptions>(options => options.AllowedHosts = ["localhost"]);

        // Reports a wrong body as an exception, so the code below can answer with a message.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        // Without this, {"company": null} would put null into a string that must not be null.
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.RespectNullableAnnotations = true);

        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (BadHttpRequestException exception)
            {
                // 415 if the body is not marked as JSON, 400 if it cannot be read.
                context.Response.StatusCode = exception.StatusCode;
                await context.Response.WriteAsJsonAsync(
                    new { error = "Send the application as JSON with text fields and the day as YYYY-MM-DD." });
            }
        });

        // Errors without a text, for example for an id that is too large for a number, get one here.
        app.UseStatusCodePages(context => context.HttpContext.Response.WriteAsJsonAsync(
            new { error = $"The server cannot answer this request (status {context.HttpContext.Response.StatusCode})." }));

        app.Use(async (context, next) =>
        {
            // Only files of this app may run or load, and no other website may show the page inside a frame.
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'";
            // The browser has to ask for the current files, otherwise it can keep an old page after an update.
            context.Response.Headers.CacheControl = "no-cache";
            await next(context);
        });

        // Serves the folder wwwroot, with index.html for the address "/".
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/api/applications", () => database.List());

        app.MapGet("/api/applications/{id:int}", (int id) =>
            database.Find(id) is { } details ? Results.Ok(details) : UnknownId());

        app.MapPost("/api/applications", (ApplicationInput body) =>
        {
            var input = Rules.Trim(body);
            var error = Rules.FindError(input);
            if (error is not null) return Results.BadRequest(new { error });

            var id = database.Create(input);
            return Results.Created($"/api/applications/{id}", database.Find(id));
        });

        app.MapPut("/api/applications/{id:int}", (int id, ApplicationInput body) =>
        {
            var input = Rules.Trim(body);
            var error = Rules.FindError(input) ?? database.Update(id, input);
            if (error is not null) return Results.BadRequest(new { error });

            return database.Find(id) is { } details ? Results.Ok(details) : UnknownId();
        });

        app.MapDelete("/api/applications/{id:int}", (int id) =>
            database.Delete(id) ? Results.NoContent() : UnknownId());

        app.MapDelete("/api/applications/{id:int}/history/last", (int id) =>
        {
            var error = database.UndoLastChange(id);
            if (error is not null) return Results.BadRequest(new { error });

            return database.Find(id) is { } details ? Results.Ok(details) : UnknownId();
        });

        app.MapGet("/api/statistics", () => database.GetStatistics());

        return app;
    }

    private static IResult UnknownId() =>
        Results.NotFound(new { error = "This application does not exist. It may have been deleted." });
}
