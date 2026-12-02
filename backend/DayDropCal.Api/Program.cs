using System.Text.Json.Serialization;
using DayDropCal.Api;
using DayDropCal.Api.Private;
using DayDropCal.Core;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using System.Net;

var builder = WebApplication.CreateBuilder(args);
var mode = builder.Configuration["Calendar:Mode"];
var isDemo = string.Equals(mode, "Demo", StringComparison.OrdinalIgnoreCase);
var isSetup = string.Equals(mode, "Setup", StringComparison.Ordinal);
var isPrivateTest = string.Equals(mode, "PrivateTest", StringComparison.Ordinal);
var isPreview = string.Equals(mode, "Preview", StringComparison.Ordinal);
if (!isDemo && !isSetup && !isPrivateTest && !isPreview && !string.Equals(mode, "Private", StringComparison.Ordinal))
    throw new InvalidOperationException("Choose explicit Calendar__Mode=Demo, Private, or Setup.");
var publicOrigin = builder.Configuration["Calendar:PublicOrigin"]?.TrimEnd('/');
if (publicOrigin is not null && (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var originUri)
    || (originUri.Scheme != "https" && !(isPrivateTest && originUri.Scheme == "http" && originUri.IsLoopback))
    || originUri.AbsolutePath != "/" || originUri.Query.Length != 0 || originUri.Fragment.Length != 0 || originUri.UserInfo.Length != 0))
    throw new InvalidOperationException("Calendar:PublicOrigin must be an HTTPS origin without a path.");
if (!isDemo && !isSetup)
{
    if (publicOrigin is null) throw new InvalidOperationException("Private mode requires Calendar:PublicOrigin.");
    builder.Services.AddPrivateCalendar(builder.Configuration, builder.Environment, publicOrigin, isPrivateTest, isPreview);
}
else if (isDemo) builder.Services.AddMemoryCache(options => options.SizeLimit = 5000);
builder.Services.AddSingleton(TimeProvider.System);
var trustAzureIngress = builder.Configuration.GetValue<bool>("Calendar:TrustAzureIngress");
var demoRequestsPerMinute = builder.Configuration.GetValue("Calendar:DemoRequestsPerMinute", 600);
if (demoRequestsPerMinute <= 0) throw new InvalidOperationException("Calendar:DemoRequestsPerMinute must be positive.");
string ClientAddress(HttpContext context)
{
    // Azure Container Apps appends its trusted client address as the rightmost forwarded value.
    // Only enable this on a deployment reached exclusively through that ingress.
    if (trustAzureIngress && IPAddress.TryParse(context.Request.Headers["X-Forwarded-For"].ToString().Split(',').Last().Trim(), out var forwarded))
        return forwarded.ToString();
    return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    if (isDemo)
    {
        // The public demo shares one small replica. Bound API work even behind a reverse proxy.
        PartitionedRateLimiter<HttpContext> Limit(Func<HttpContext, string> key, int permits) =>
            PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments("/api")
                    ? RateLimitPartition.GetFixedWindowLimiter(key(context), _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                    })
                    : RateLimitPartition.GetNoLimiter("public-assets"));
        options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            Limit(ClientAddress, 120), Limit(_ => "demo-api", demoRequestsPerMinute));
    }
    options.OnRejected = async (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString();
        await Results.Problem("Too many requests. Please try again shortly.", statusCode: 429).ExecuteAsync(context.HttpContext);
    };
    options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ClientAddress(ctx), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
var publicHost = publicOrigin is null ? null : new Uri(publicOrigin).Authority;
// Only the public demonstration may redirect explicitly configured alias hosts.
// Never accept alias hosts for a private calendar, or redirect a mutation cross-origin.
var redirectHosts = isDemo && publicOrigin is not null
    ? (builder.Configuration["Calendar:RedirectHosts"] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase)
    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
app.Use(async (context, next) =>
{
    if (publicHost is not null && !string.Equals(context.Request.Host.Value, publicHost, StringComparison.OrdinalIgnoreCase)
        && context.Request.Host.Value is { } alias && redirectHosts.Contains(alias) && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
        && !context.Request.Path.StartsWithSegments("/api") && context.Request.Path != "/healthz")
    {
        context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000";
        context.Response.Redirect(publicOrigin! + context.Request.PathBase.ToUriComponent() + context.Request.Path.ToUriComponent() + context.Request.QueryString.ToUriComponent(), permanent: true, preserveMethod: true);
        return;
    }
    if (publicHost is not null && context.Request.Path != "/healthz" && !string.Equals(context.Request.Host.Value, publicHost, StringComparison.OrdinalIgnoreCase))
    { context.Response.StatusCode = 400; return; }
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (!isDemo) context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    if (publicOrigin?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true) context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; frame-src https://www.youtube-nocookie.com https://player.vimeo.com https://open.spotify.com; media-src 'self' https:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            var expected = publicOrigin ?? $"{context.Request.Scheme}://{context.Request.Host}";
            var photo = !isDemo && HttpMethods.IsPost(context.Request.Method) && context.Request.Path == "/api/admin/media";
            if (context.Request.Headers.Origin != expected || context.Request.Headers["X-Countdown-Request"] != "1" || !(photo ? PrivateMedia.AllowedContentType(context.Request.ContentType) : context.Request.HasJsonContentType()))
            { context.Response.StatusCode = 403; return; }
            if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                if (photo) limit.MaxRequestBodySize = PrivateMedia.MaxUploadBytes;
                else if (!isDemo && HttpMethods.IsPut(context.Request.Method) && context.Request.Path == "/api/admin/welcome") limit.MaxRequestBodySize = 32 * 1024;
                else if (!isDemo && HttpMethods.IsPost(context.Request.Method) && (context.Request.Path == "/api/admin/format-preview" || (context.Request.Path.StartsWithSegments("/api/admin/recipients") && context.Request.Path.Value?.EndsWith("/invitation", StringComparison.Ordinal) == true))) limit.MaxRequestBodySize = 64 * 1024;
                else if (!isDemo && ((HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsPatch(context.Request.Method)) && context.Request.Path == "/api/admin/season/draft"
                    || HttpMethods.IsPost(context.Request.Method) && context.Request.Path == "/api/admin/season/preview")) limit.MaxRequestBodySize = 4_000_000;
            }
        }
    }
    try { await next(); }
    catch (CalendarRuleException ex) when (!context.Response.HasStarted)
    {
        await Results.Problem(ex.Message, statusCode: ex.StatusCode).ExecuteAsync(context);
    }
    catch (StorageConflictException) when (!context.Response.HasStarted)
    {
        await Results.Problem("Your calendar changed. Please try again.", statusCode: 409).ExecuteAsync(context);
    }
    catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
    {
        await Results.Problem("The request could not be accepted.", statusCode: ex.StatusCode).ExecuteAsync(context);
    }
    catch (Exception ex) when (!context.Response.HasStarted && ex is Azure.RequestFailedException or InvalidDataException or System.Text.Json.JsonException)
    {
        app.Logger.LogWarning("Private storage is unavailable or contains an invalid document.");
        await Results.Problem("The calendar is temporarily unavailable. Please try again.", statusCode: 503).ExecuteAsync(context);
    }
    catch (Exception) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
    {
        app.Logger.LogError("An unexpected calendar request failed.");
        await Results.Problem("An unexpected calendar error occurred. Please try again.", statusCode: 500).ExecuteAsync(context);
    }
});
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
if (isSetup)
{
    // Reserve a family domain before credentials are configured. No app shell, auth,
    // private storage, email sender, demo data, or calendar APIs exist in this mode.
    app.MapGet("/", () => Results.Content("""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="robots" content="noindex,nofollow"><title>DayDropCal · Coming soon</title><link rel="stylesheet" href="/setup.css"></head>
        <body><main><p class="brand">Day Drop Cal</p><h1>A little joy is on the way.</h1><p>This private calendar is being set up. Please check back later.</p><footer>Made with love by <a href="https://harder.dev/">Harder Labs</a></footer></main></body></html>
        """, "text/html; charset=utf-8"));
    app.MapGet("/setup.css", () => Results.File(Path.Combine(app.Environment.WebRootPath, "setup.css"), "text/css"));
    app.Run();
    return;
}
// Prerendered files are served only through the explicitly mapped public
// routes, not as an alternate set of URLs on private family deployments.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/public-pages", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 404;
        return;
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache"
});
app.UseRateLimiter();
var appShell = isDemo ? "public-pages/app.html" : "index.html";
if (isDemo)
{
    app.MapDemo(publicOrigin);
    // Static HTML is produced once by Vite/Vue during the build. No database,
    // JavaScript execution, or server-side rendering is needed per request.
    var publicDirectory = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "public-pages");
    foreach (var (route, file) in new[] { ("/", "home.html"), ("/setup", "setup.html"), ("/ai-setup", "ai-setup.html"),
        ("/create-calendar", "create-calendar.html"), ("/content-types", "content-types.html") })
    {
        var filePath = Path.Combine(publicDirectory, file);
        app.MapMethods(route, ["GET", "HEAD"], (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            return Results.File(filePath, "text/html; charset=utf-8");
        });
    }
    app.MapMethods("/robots.txt", ["GET", "HEAD"], () => Results.File(Path.Combine(publicDirectory, "robots.txt"), "text/plain; charset=utf-8"));
    app.MapMethods("/sitemap.xml", ["GET", "HEAD"], () => Results.File(Path.Combine(publicDirectory, "sitemap.xml"), "application/xml; charset=utf-8"));
    app.MapFallbackToFile("/demo", appShell);
    foreach (var route in new[] { "/login", "/admin", "/admin/login", "/auth/confirm" })
        app.MapMethods(route, ["GET", "HEAD"], () => Results.Redirect("/demo"));
}
else
{
    await app.Services.GetRequiredService<PrivateAccounts>().InitializeAsync();
    app.MapPrivateCalendar();
    app.MapMethods("/robots.txt", ["GET", "HEAD"], () => Results.Text("User-agent: *\nDisallow: /\n", "text/plain; charset=utf-8"));
}
app.MapFallbackToFile("/years/{year:int}", appShell);
app.MapFallbackToFile("/years/{year:int}/days/{day:int}", appShell);
app.MapFallbackToFile("/settings", appShell);
if (!isDemo)
{
    app.MapFallbackToFile("/login", appShell);
    app.MapFallbackToFile("/auth/confirm", appShell);
    app.MapFallbackToFile("/admin", appShell);
    app.MapFallbackToFile("/admin/login", appShell);
}
app.Run();

public partial class Program { }
