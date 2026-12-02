using System.Security.Cryptography;
using DayDropCal.Core;
using Microsoft.Extensions.Caching.Memory;

namespace DayDropCal.Api;

public static class DemoEndpoints
{
    public static void MapDemo(this WebApplication app, string? publicOrigin)
    {
        var season = SeasonLoader.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-season.json")));
        var calendar = season.Calendars.Single();
        var localDate = new DateOnly(season.Year, 12, 12);
        var demoNow = new DateTimeOffset(season.Year, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var cutoff = new DateOnly(season.Year, 12, 31);
        var gifts = new Dictionary<string, GiftAssignment>
        {
            ["demo-cocoa"] = new("demo", new DateOnly(season.Year, 12, 5), "gift", "DEMO-NOT-REDEEMABLE"),
            ["demo-movie"] = new("demo", new DateOnly(season.Year, 12, 10), "movie-card", "DEMO-MOVIE-NIGHT"),
            ["demo-movie-link"] = new("demo", new DateOnly(season.Year, 12, 10), "movie-link", "https://example.com/"),
            ["demo-cozy"] = new("demo", new DateOnly(season.Year, 12, 12), "cozy-card", "DEMO-COZY-NIGHT")
        };
        var mediaDirectory = Path.Combine(AppContext.BaseDirectory, "demo-media");
        var cache = app.Services.GetRequiredService<IMemoryCache>();
        var sessionLock = new object();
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
        app.MapPost("/api/years/{year:int}/days/{day:int}/open", (int year, int day, EmptyRequest? _, HttpContext ctx) => WithDay(year, day, ctx, (definition, progress) =>
        {
            progress.FirstOpenedAt ??= demoNow;
            SimulateEmailDispatch(definition, progress);
            return Results.Ok(Project(day, definition, progress));
        }, createSession: true));
        app.MapPost("/api/years/{year:int}/days/{day:int}/challenges/{id}/attempts", (int year, int day, string id, AttemptRequest request, HttpContext ctx) => WithDay(year, day, ctx, (definition, progress) =>
        {
            if (progress.FirstOpenedAt is null) return Results.Problem("Open the door before answering.", statusCode: 409);
            var result = DayRules.Attempt(definition, progress, id, request);
            SimulateEmailDispatch(definition, progress);
            return Results.Ok(new { result.Outcome, result.AttemptsRemaining, day = Project(day, definition, progress) });
        }));
        app.MapPost("/api/years/{year:int}/days/{day:int}/videos/{id}/started", (int year, int day, string id, EmptyRequest? _, HttpContext ctx) => WithDay(year, day, ctx, (definition, progress) =>
        {
            DayRules.MarkVideoStarted(definition, progress, id);
            SimulateEmailDispatch(definition, progress);
            return Results.Ok(Project(day, definition, progress));
        }));
        // Fictional images use the same visible-block projection and date/answer gates as private media.
        app.MapGet("/api/years/{year:int}/days/{day:int}/blocks/{id}/media/{index:int}", (int year, int day, string id, int index, HttpContext ctx) =>
            WithDay(year, day, ctx, (definition, progress) =>
            {
                var block = definition.Blocks.FirstOrDefault(b => b.Id == id && DayRules.IsVisible(b, progress));
                if (block is null) return Results.NotFound();
                var photos = DayRules.GetPhotos(block);
                if (index < 0 || index >= photos.Count) return Results.NotFound();
                var file = Path.Combine(mediaDirectory, photos[index].MediaId + ".jpg");
                return File.Exists(file) ? Results.File(file, "image/jpeg") : Results.NotFound();
            }));
        app.MapPost("/api/years/{year:int}/days/{day:int}/gifts/{id}/send", (int year, int day, string id, EmptyRequest? _, HttpContext ctx) =>
            WithDay(year, day, ctx, (definition, progress) =>
            {
                if (progress.FirstOpenedAt is null) return Results.Conflict();
                var gift = definition.Blocks.OfType<GiftDefinition>().FirstOrDefault(b => b.Id == id && DayRules.IsVisible(b, progress));
                return gift is not null && GiftCode(day, gift) is not null
                    ? Results.Ok(new { state = "sent" }) : Results.NotFound();
            }));
        app.MapPost("/api/demo/reset", (EmptyRequest? _, HttpContext ctx) =>
        {
            var session = Session(ctx);
            if (session is not null) lock (session) session.Clear();
            return Results.NoContent();
        });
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
        string? GiftCode(int day, GiftDefinition gift) => gifts.TryGetValue(gift.GiftRef, out var assignment)
                && assignment.RecipientId == calendar.RecipientId && assignment.Date == new DateOnly(season.Year, 12, day) && assignment.BlockId == gift.Id ? assignment.Code : null;
        object Project(int day, DayDefinition definition, DayProgress progress) => new
        {
            year = season.Year, day, mode = "demo", state = progress.FirstOpenedAt is null ? "available" : "opened",
            blocks = DayRules.Project(definition, progress, gift => GiftCode(day, gift),
                    (blockId, index, _) => $"/api/years/{season.Year}/days/{day}/blocks/{blockId}/media/{index}")
                .Select(block => block is { Type: "email", EmailSent: true } && definition.Blocks.OfType<EmailDefinition>().FirstOrDefault(e => e.Id == block.Id) is { } mail
                    ? block with { DemoEmailSubject = mail.Subject, DemoEmailText = mail.Text } : block).ToArray()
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
                if (!cache.TryGetValue(token, out _))
                {
                    // Demo progress is disposable. Prefer admitting new visitors when the cache is full.
                    if (cache is MemoryCache memory) memory.Compact(0.1);
                    cache.Set(token, progress, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(24) });
                    if (!cache.TryGetValue(token, out _)) return null;
                }
                context.Response.Cookies.Append(cookie, token, new CookieOptions { HttpOnly = true, Secure = publicOrigin is not null || context.Request.IsHttps, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromHours(24), IsEssential = true });
                return progress;
            }
        }
    }
}
