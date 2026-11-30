using System.Text.Json.Serialization;
using Countdown.Api;
using Countdown.Api.Private;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var mode = builder.Configuration["Calendar:Mode"];
var isDemo = string.Equals(mode, "Demo", StringComparison.OrdinalIgnoreCase);
var isPrivateTest = string.Equals(mode, "PrivateTest", StringComparison.Ordinal);
var isPreview = string.Equals(mode, "Preview", StringComparison.Ordinal);
if (!isDemo && !isPrivateTest && !isPreview && !string.Equals(mode, "Private", StringComparison.Ordinal))
    throw new InvalidOperationException("Choose explicit Calendar__Mode=Demo or Private.");
var publicOrigin = builder.Configuration["Calendar:PublicOrigin"]?.TrimEnd('/');
if (publicOrigin is not null && (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var originUri)
    || (originUri.Scheme != "https" && !(isPrivateTest && originUri.Scheme == "http" && originUri.IsLoopback))
    || originUri.AbsolutePath != "/" || originUri.Query.Length != 0 || originUri.Fragment.Length != 0 || originUri.UserInfo.Length != 0))
    throw new InvalidOperationException("Calendar:PublicOrigin must be an HTTPS origin without a path.");
if (!isDemo)
{
    if (publicOrigin is null) throw new InvalidOperationException("Private mode requires Calendar:PublicOrigin.");
    builder.Services.AddPrivateCalendar(builder.Configuration, builder.Environment, publicOrigin, isPrivateTest, isPreview);
}
else builder.Services.AddMemoryCache(options => options.SizeLimit = 5000);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions
        { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
var publicHost = publicOrigin is null ? null : new Uri(publicOrigin).Authority;
app.Use(async (context, next) =>
{
    if (publicHost is not null && context.Request.Path != "/healthz" && !string.Equals(context.Request.Host.Value, publicHost, StringComparison.OrdinalIgnoreCase))
    { context.Response.StatusCode = 400; return; }
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (!isDemo) context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    if (publicOrigin?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true) context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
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
                else if (!isDemo && HttpMethods.IsPut(context.Request.Method) && context.Request.Path == "/api/admin/season/draft") limit.MaxRequestBodySize = 4_000_000;
            }
        }
    }
    try { await next(); }
    catch (StorageConflictException) when (!context.Response.HasStarted)
    {
        await Results.Problem("Your calendar changed. Please try again.", statusCode: 409).ExecuteAsync(context);
    }
    catch (Exception ex) when (!context.Response.HasStarted && ex is Azure.RequestFailedException or InvalidDataException or System.Text.Json.JsonException)
    {
        app.Logger.LogWarning("Private storage is unavailable or contains an invalid document.");
        await Results.Problem("The calendar is temporarily unavailable. Please try again.", statusCode: 503).ExecuteAsync(context);
    }
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache"
});
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

app.UseRateLimiter();
if (isDemo) app.MapDemo(publicOrigin);
else
{
    await app.Services.GetRequiredService<PrivateAccounts>().InitializeAsync();
    app.MapPrivateCalendar();
}
app.MapFallbackToFile("/years/{year:int}", "index.html");
app.MapFallbackToFile("/years/{year:int}/days/{day:int}", "index.html");
app.MapFallbackToFile("/settings", "index.html");
app.MapFallbackToFile("/login", "index.html");
app.MapFallbackToFile("/auth/confirm", "index.html");
app.MapFallbackToFile("/admin", "index.html");
app.MapFallbackToFile("/admin/login", "index.html");
app.Run();

public partial class Program { }
