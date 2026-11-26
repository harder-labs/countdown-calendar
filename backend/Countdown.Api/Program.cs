using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Countdown.Core;
using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);
// Never implicitly run a public demo as a private family deployment.
if (!string.Equals(builder.Configuration["Calendar:Mode"], "Demo", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Only explicit Calendar__Mode=Demo is supported in this initial release.");
var season = SeasonLoader.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-season.json")));
var calendar = season.Calendars.Single();
var localDate = new DateOnly(season.Year, 12, 5);
var demoNow = new DateTimeOffset(season.Year, 12, 5, 12, 0, 0, TimeSpan.Zero);
var cutoff = new DateOnly(season.Year, 12, 31);
var gifts = new Dictionary<string, GiftAssignment>
{
    ["demo-cocoa"] = new("demo", new DateOnly(season.Year, 12, 5), "gift", "DEMO-NOT-REDEEMABLE")
};
builder.Services.AddMemoryCache(options => options.SizeLimit = 5000);
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16 * 1024);
var app = builder.Build();
var cache = app.Services.GetRequiredService<IMemoryCache>();
var sessionLock = new object();
var publicOrigin = builder.Configuration["Calendar:PublicOrigin"]?.TrimEnd('/');
if (publicOrigin is not null && (!Uri.TryCreate(publicOrigin, UriKind.Absolute, out var originUri) || originUri.Scheme != "https" || originUri.AbsolutePath != "/" || originUri.Query.Length != 0 || originUri.Fragment.Length != 0 || originUri.UserInfo.Length != 0))
    throw new InvalidOperationException("Calendar:PublicOrigin must be an HTTPS origin without a path.");
var publicHost = publicOrigin is null ? null : new Uri(publicOrigin).Authority;
app.Use(async (context, next) =>
{
    if (publicHost is not null && context.Request.Path != "/healthz" && !string.Equals(context.Request.Host.Value, publicHost, StringComparison.OrdinalIgnoreCase))
    { context.Response.StatusCode = 400; return; }
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (publicOrigin is not null) context.Response.Headers["Strict-Transport-Security"] = "max-age=31536000";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            var expected = publicOrigin ?? $"{context.Request.Scheme}://{context.Request.Host}";
            if (context.Request.Headers.Origin != expected || context.Request.Headers["X-Countdown-Request"] != "1" || !context.Request.HasJsonContentType())
            { context.Response.StatusCode = 403; return; }
        }
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache"
});
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/me", () => Results.Ok(new { displayName = "Winter explorer", year = season.Year, mode = "demo", localDate }));
app.MapGet("/api/years/{year:int}/calendar", (int year, HttpContext context) =>
{
    if (year != season.Year) return Results.NotFound();
    var session = Session(context) ?? new();
    lock (session)
    {
        return Results.Ok(new { year, localDate, items = Enumerable.Range(1, 24).Select(day => new { day, state = !Available(day) ? "locked" : session.TryGetValue(day, out var p) && p.FirstOpenedAt is not null ? "opened" : "available" }).ToArray() });
    }
});
app.MapGet("/api/years/{year:int}/days/{day:int}", (int year, int day, HttpContext ctx) => WithDay(year, day, ctx, (definition, progress) => Results.Ok(Project(day, definition, progress))));
app.MapPost("/api/years/{year:int}/days/{day:int}/open", (int year, int day, HttpContext ctx) => WithDay(year, day, ctx, (definition, progress) =>
{
    progress.FirstOpenedAt ??= demoNow;
    SimulateEmailDispatch(definition, progress);
    return Results.Ok(Project(day, definition, progress));
}, createSession: true));
app.MapPost("/api/years/{year:int}/days/{day:int}/challenges/{id}/attempts", (int year, int day, string id, AttemptRequest request, HttpContext ctx) => WithDay(year, day, ctx, (definition, progress) =>
{
    if (progress.FirstOpenedAt is null) return Results.Problem("Open the door before answering.", statusCode: 409);
    try
    {
        var result = DayRules.Attempt(definition, progress, id, request);
        SimulateEmailDispatch(definition, progress);
        return Results.Ok(new { result.Outcome, result.AttemptsRemaining, day = Project(day, definition, progress) });
    }
    catch (KeyNotFoundException) { return Results.NotFound(); }
    catch (ArgumentException ex) { return Results.Problem(ex.Message, statusCode: 400); }
    catch (InvalidOperationException ex) { return Results.Problem(ex.Message, statusCode: 409); }
}));
app.MapPost("/api/demo/reset", (HttpContext ctx) =>
{
    var session = Session(ctx);
    if (session is not null) lock (session) session.Clear();
    return Results.NoContent();
});
app.MapFallbackToFile("/years/{year:int}", "index.html");
app.MapFallbackToFile("/years/{year:int}/days/{day:int}", "index.html");
app.MapFallbackToFile("/settings", "index.html");
app.Run();

bool Available(int day) => Availability.IsAvailable(season.Year, day, localDate, cutoff);
// Only the public fictional demo uses this simulated sender. Private mode will use Resend.
void SimulateEmailDispatch(DayDefinition definition, DayProgress progress)
{
    foreach (var email in DayRules.EligibleEmails(definition, progress))
        DayRules.MarkEmailSent(definition, progress, email.Id);
}
IResult WithDay(int year, int day, HttpContext context, Func<DayDefinition, DayProgress, IResult> action, bool createSession = false)
{
    if (year != season.Year || day is < 1 or > 24) return Results.NotFound();
    if (!Available(day)) return Results.Problem("This door is not available yet.", statusCode: 423);
    var session = Session(context, createSession);
    if (session is null && createSession) return Results.Problem("The demo is busy. Please try again shortly.", statusCode: 503);
    session ??= new();
    lock (session)
    {
        if (!session.TryGetValue(day, out var progress)) session[day] = progress = new();
        return action(calendar.Days[new DateOnly(year, 12, day)], progress);
    }
}
object Project(int day, DayDefinition definition, DayProgress progress) => new
{
    year = season.Year, day, state = progress.FirstOpenedAt is null ? "available" : "opened",
    blocks = DayRules.Project(definition, progress, gift => gifts.TryGetValue(gift.GiftRef, out var assignment)
        && assignment.RecipientId == calendar.RecipientId && assignment.Date == new DateOnly(season.Year, 12, day) && assignment.BlockId == gift.Id ? assignment.Code : null)
};
Dictionary<int, DayProgress>? Session(HttpContext context, bool create = false)
{
    const string cookie = "countdown-demo";
    lock (sessionLock)
    {
        if (context.Request.Cookies.TryGetValue(cookie, out var existing) && cache.TryGetValue<Dictionary<int, DayProgress>>(existing, out var saved) && saved is not null) return saved;
        if (!create) return null;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var progress = new Dictionary<int, DayProgress>();
        cache.Set(token, progress, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(24) });
        if (!cache.TryGetValue(token, out _)) return null;
        context.Response.Cookies.Append(cookie, token, new CookieOptions { HttpOnly = true, Secure = publicOrigin is not null || context.Request.IsHttps, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromHours(24), IsEssential = true });
        return progress;
    }
}
