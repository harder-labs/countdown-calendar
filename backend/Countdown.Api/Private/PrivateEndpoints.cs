using Countdown.Core;

namespace Countdown.Api.Private;

public sealed record EmailPreference(bool AutomaticEmail);
public sealed record ReminderPreference(bool Email, bool Push);

public static class PrivateEndpoints
{
    private const string AccountItem = "countdown-account";
    private static Account Current(HttpContext context) => (Account)context.Items[AccountItem]!;

    public static void MapPrivateCalendar(this WebApplication app)
    {
        var accounts = app.Services.GetRequiredService<PrivateAccounts>();
        var calendars = app.Services.GetRequiredService<PrivateCalendars>();
        var options = app.Services.GetRequiredService<PrivateOptions>();
        var content = app.Services.GetRequiredService<PrivateContent>();
        var media = app.Services.GetRequiredService<PrivateMedia>();
        var blobs = app.Services.GetRequiredService<BlobDocuments>();
        var push = app.Services.GetRequiredService<CalendarPush>();
        var pushSettings = app.Services.GetRequiredService<PushSettings>();

        app.MapPost("/api/auth/request-link", async (LinkRequest request, HttpContext context) =>
        {
            await accounts.RequestLink(request, context.RequestAborted);
            return Results.Accepted();
        }).RequireRateLimiting("login");
        app.MapPost("/api/auth/exchange", async (ExchangeRequest request, HttpContext context) =>
        {
            var session = await accounts.Exchange(request, context.RequestAborted);
            if (session is null) return Results.Problem("This sign-in link is invalid or expired. Request a fresh link.", statusCode: 401);
            context.Response.Cookies.Append(accounts.CookieName(session.Role), $"{session.AccountId}.{session.Secret}", accounts.CookieOptions(session.ExpiresAt));
            return Results.Ok(new { role = session.Role, returnPath = session.ReturnPath });
        }).RequireRateLimiting("login");
        app.MapPost("/api/auth/logout", async (ExchangeRequest request, HttpContext context) =>
        {
            if (request.Purpose is not (PrivateAccounts.Admin or PrivateAccounts.Recipient)) return Results.BadRequest();
            await accounts.Logout(context, request.Purpose);
            return Results.NoContent();
        });

        RouteGroupBuilder Authorized(string prefix, string role) => app.MapGroup(prefix).AddEndpointFilter(async (invocation, next) =>
        {
            var account = await accounts.Resolve(invocation.HttpContext, role);
            if (account is null) return Results.Unauthorized();
            invocation.HttpContext.Items[AccountItem] = account;
            return await next(invocation);
        });

        var recipient = Authorized("/api", PrivateAccounts.Recipient);
        recipient.MapGet("/me", (HttpContext context) =>
        {
            var account = Current(context);
            return Results.Ok(new { account.DisplayName, options.Year, mode = "private", account.IsTest, account.TimeZone, account.AutomaticEmail, account.ReminderEmail, account.ReminderPush, pushPublicKey = pushSettings.Enabled ? pushSettings.PublicKey : null, preview = options.PreviewMode, localDate = calendars.LocalDate(account) });
        });
        recipient.MapGet("/years/{year:int}/calendar", async (int year, HttpContext context) =>
        {
            var calendar = await calendars.Calendar(Current(context), year, context.RequestAborted);
            return calendar is null ? Results.NotFound() : Results.Ok(calendar);
        });
        recipient.MapPost("/preferences/email", async (EmailPreference preference, HttpContext c) =>
        {
            var account = await accounts.SetAutomaticEmail(Current(c).Id, preference.AutomaticEmail, c.RequestAborted);
            return account is null ? Results.NotFound() : Results.Ok(new { account.AutomaticEmail });
        });
        recipient.MapPost("/preferences/reminders", async (ReminderPreference input, HttpContext c) =>
        {
            var account = await accounts.SetReminders(Current(c).Id, input.Email, input.Push && pushSettings.Enabled, c.RequestAborted);
            return account is null ? Results.NotFound() : Results.Ok(new { account.ReminderEmail, account.ReminderPush });
        });
        recipient.MapPost("/push/subscribe", async (PushInput input, HttpContext c) =>
        {
            try { await push.Subscribe(Current(c), accounts.SessionHash(c)!, input, c.RequestAborted); return Results.NoContent(); }
            catch (ArgumentException ex) { return Results.Problem(ex.Message, statusCode: 400); }
        });
        recipient.MapPost("/push/unsubscribe", async (PushInput input, HttpContext c) =>
        {
            await push.Unsubscribe(Current(c), accounts.SessionHash(c)!, input.Endpoint, c.RequestAborted);
            return Results.NoContent();
        });
        recipient.MapPost("/push/test", async (EmptyRequest? _, HttpContext c) =>
        {
            await push.Send(Current(c), accounts.SessionHash(c), Current(c).Id + "/" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 300), $"/years/{options.Year}", true, c.RequestAborted);
            return Results.Accepted();
        });
        recipient.MapPost("/years/{year:int}/days/{day:int}/gifts/{id}/send", (int year, int day, string id, EmptyRequest? _, HttpContext c) =>
            WithDay(year, day, c, async d => Results.Ok(await calendars.SendGift(d, id, c.RequestAborted))));
        recipient.MapGet("/years/{year:int}/days/{day:int}", (int year, int day, HttpContext c) =>
            WithDay(year, day, c, async d => Results.Ok(await calendars.ReadDay(d, c.RequestAborted))));
        recipient.MapPost("/years/{year:int}/days/{day:int}/open", (int year, int day, EmptyRequest? _, HttpContext c) =>
            WithDay(year, day, c, async d => Results.Ok(await calendars.Open(d, c.RequestAborted))));
        recipient.MapPost("/years/{year:int}/days/{day:int}/challenges/{id}/attempts", (int year, int day, string id, AttemptRequest request, HttpContext c) =>
            WithDay(year, day, c, async d => Results.Ok(await calendars.Attempt(d, id, request, c.RequestAborted))));
        recipient.MapPost("/years/{year:int}/days/{day:int}/emails/{id}/send", (int year, int day, string id, EmptyRequest? _, HttpContext c) =>
            WithDay(year, day, c, async d => Results.Ok(await calendars.SendEmail(d, id, c.RequestAborted))));
        recipient.MapGet("/years/{year:int}/days/{day:int}/blocks/{id}/media/{index:int}", (int year, int day, string id, int index, HttpContext c) =>
            WithDay(year, day, c, async d => PhotoResult(await calendars.Photo(d, id, index, c.RequestAborted))));

        var admin = Authorized("/api/admin", PrivateAccounts.Admin);
        admin.MapGet("/me", (HttpContext c) => Results.Ok(new { Current(c).DisplayName, options.Year, role = "admin", preview = options.PreviewMode }));
        admin.MapGet("/preview-mail", async (HttpContext c) =>
        {
            if (!options.PreviewMode) return Results.NotFound();
            var keys = await blobs.Keys("state", "preview-mail/", c.RequestAborted);
            var messages = await Task.WhenAll(keys.Select(async key => (await blobs.Read<PreviewMail>("state", key, c.RequestAborted))?.Value));
            return Results.Ok(messages.OfType<PreviewMail>().OrderByDescending(m => m.SentAt));
        });
        admin.MapGet("/recipients", (Func<HttpContext, Task<IResult>>)(async c => Results.Ok((await accounts.List(c.RequestAborted))
            .Where(a => a.Role == PrivateAccounts.Recipient).Select(AdminProfile).ToArray())));
        admin.MapPost("/recipients", async (CreateRecipient input, HttpContext c) =>
            await Change(async () => await accounts.Create(input, c.RequestAborted)));
        admin.MapPut("/recipients/{id}", async (string id, UpdateRecipient input, HttpContext c) =>
            await Change(() => accounts.Update(id, input, c.RequestAborted)));
        admin.MapPost("/recipients/{id}/test-clock", async (string id, SetTestClock input, HttpContext c) =>
            await Change(() => accounts.SetClock(id, input, c.RequestAborted)));
        admin.MapPost("/recipients/{id}/reset", async (string id, EmptyRequest? _, HttpContext c) =>
            await Change(() => accounts.ResetTest(id, c.RequestAborted)));
        admin.MapPost("/recipients/{id}/revoke", async (string id, EmptyRequest? _, HttpContext c) =>
            await Change(() => accounts.Revoke(id, c.RequestAborted)));
        admin.MapGet("/recipients/{id}/progress", async (string id, HttpContext c) =>
            await accounts.FindRecipient(id, c.RequestAborted) is { } account
                ? Results.Ok(await calendars.AdminProgress(account, c.RequestAborted)) : Results.NotFound());
        admin.MapGet("/season/draft", (Func<HttpContext, Task<IResult>>)(async c => Results.Ok(await content.Draft(c.RequestAborted))));
        admin.MapPut("/season/draft", async (SaveDraftRequest input, HttpContext c) =>
            await Author(async () => Results.Ok(await content.Save(input, c.RequestAborted))));
        admin.MapPost("/season/publish", async (PublishDraftRequest input, HttpContext c) =>
            await Author(async () => Results.Ok(await content.Publish(input, c.RequestAborted))));
        admin.MapPost("/season/preview", async (PreviewRequest input, HttpContext c) =>
            await Author(async () => await content.Preview(input, c.RequestAborted) is { } preview ? Results.Ok(preview) : Results.NotFound()));
        admin.MapPost("/media", (Func<HttpContext, Task<IResult>>)(async c =>
            await Author(async () => Results.Ok(new { mediaId = await media.Upload(c.Request, c.RequestAborted) }))));
        admin.MapGet("/media/{id}", async (string id, HttpContext c) => PhotoResult(await media.Read(id, c.RequestAborted)));

        async Task<IResult> WithDay(int year, int day, HttpContext context, Func<PrivateDayContext, Task<IResult>> action)
        {
            var account = Current(context);
            if (year != options.Year || day is < 1 or > 24) return Results.NotFound();
            if (!calendars.Available(account, year, day)) return Results.Problem("This door is not available.", statusCode: 423);
            var definition = await calendars.Day(account, year, day, context.RequestAborted);
            if (definition is null) return Results.NotFound();
            try { return await action(definition); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.Problem(ex.Message, statusCode: 400); }
            catch (InvalidOperationException ex) { return Results.Problem(ex.Message, statusCode: 409); }
        }

        static object AdminProfile(Account a) => new { a.Id, a.Email, a.DisplayName, a.TimeZone, a.Active, a.IsTest, a.TestNow, a.AutomaticEmail, a.ProgressVersion };
        static IResult PhotoResult(StoredPhoto? photo) => photo is null ? Results.NotFound() : Results.File(photo.Bytes, photo.ContentType);
        static async Task<IResult> Author(Func<Task<IResult>> action)
        {
            try { return await action(); }
            catch (InvalidDataException ex) { return Results.Problem(ex.Message, statusCode: 400); }
            catch (ArgumentException ex) { return Results.Problem(ex.Message, statusCode: 400); }
        }
        static async Task<IResult> Change(Func<Task<Account?>> action)
        {
            try
            {
                var result = await action();
                return result is null ? Results.NotFound() : Results.Ok(AdminProfile(result));
            }
            catch (ArgumentException ex) { return Results.Problem(ex.Message, statusCode: 400); }
            catch (InvalidOperationException ex) { return Results.Problem(ex.Message, statusCode: 409); }
        }
    }
}
