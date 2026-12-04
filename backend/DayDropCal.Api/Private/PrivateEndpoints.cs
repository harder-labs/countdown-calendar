using DayDropCal.Core;

namespace DayDropCal.Api.Private;

public sealed record EmailPreference(bool AutomaticEmail);
public sealed record ReminderPreference(bool Email, bool Push);
public sealed record RichTextPreviewRequest(string Text, bool Invitation = false);
public sealed record InvitationRequest(Guid RequestId, string? Subject, string? Text, string? Format);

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
        var mailbox = app.Services.GetService<PreviewMailboxSender>();
        var sender = app.Services.GetRequiredService<IEmailSender>();
        var deliveries = app.Services.GetRequiredService<DeliveryCoordinator>();
        var push = app.Services.GetRequiredService<CalendarPush>();
        var pushSettings = app.Services.GetRequiredService<PushSettings>();

        // Public by design: only the two editable welcome strings, never family calendar content.
        app.MapGet("/api/welcome", async (HttpContext c) =>
        {
            var page = await content.Welcome(c.RequestAborted);
            return Results.Ok(new { page.Heading, page.Message });
        })
            .RequireRateLimiting("login");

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
        recipient.MapGet("/me", async (HttpContext context) =>
        {
            var account = Current(context);
            return Results.Ok(new { account.DisplayName, options.Year, mode = "private", account.IsTest, account.TimeZone, account.AutomaticEmail, account.ReminderEmail, account.ReminderPush, pushPublicKey = pushSettings.Enabled ? pushSettings.PublicKey : null, preview = options.PreviewMode, localDate = calendars.LocalDate(account), calendarHero = (await content.Welcome(context.RequestAborted)).Hero });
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
            await push.Subscribe(Current(c), accounts.SessionHash(c)!, input, c.RequestAborted);
            return Results.NoContent();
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
            WithMutableDay(year, day, c, async d => Results.Ok(await calendars.SendGift(d, id, c.RequestAborted))));
        recipient.MapGet("/years/{year:int}/days/{day:int}", (int year, int day, HttpContext c) =>
            WithDay(year, day, c, async d => Results.Ok(await calendars.ReadDay(d, c.RequestAborted))));
        recipient.MapPost("/years/{year:int}/days/{day:int}/open", async (int year, int day, EmptyRequest? _, HttpContext c) =>
            Results.Ok(await calendars.Open(Current(c), year, day, c.RequestAborted)));
        recipient.MapPost("/years/{year:int}/days/{day:int}/challenges/{id}/attempts", (int year, int day, string id, AttemptRequest request, HttpContext c) =>
            WithMutableDay(year, day, c, async d => Results.Ok(await calendars.Attempt(d, id, request, c.RequestAborted))));
        recipient.MapPost("/years/{year:int}/days/{day:int}/videos/{id}/started", (int year, int day, string id, EmptyRequest? _, HttpContext c) =>
            WithMutableDay(year, day, c, async d => Results.Ok(await calendars.VideoStarted(d, id, c.RequestAborted))));
        recipient.MapPost("/years/{year:int}/days/{day:int}/emails/{id}/send", (int year, int day, string id, EmptyRequest? _, HttpContext c) =>
            WithMutableDay(year, day, c, async d => Results.Ok(await calendars.SendEmail(d, id, c.RequestAborted))));
        recipient.MapGet("/years/{year:int}/days/{day:int}/blocks/{id}/media/{index:int}", (int year, int day, string id, int index, HttpContext c) =>
            WithDay(year, day, c, async d => PhotoResult(await calendars.Photo(d, id, index, c.RequestAborted))));

        var admin = Authorized("/api/admin", PrivateAccounts.Admin);
        admin.MapGet("/welcome", (Func<HttpContext, Task<IResult>>)(async c => Results.Ok(await content.AdminWelcome(c.RequestAborted))));
        admin.MapPut("/welcome", async (WelcomeSettings input, HttpContext c) => Results.Ok(await content.SaveWelcome(input, c.RequestAborted)));
        admin.MapGet("/me", (HttpContext c) => Results.Ok(new { Current(c).Id, Current(c).DisplayName, options.Year, role = "admin", isOwner = PrivateAccounts.IsOwner(Current(c)), preview = options.PreviewMode }));
        var owner = admin.MapGroup("").AddEndpointFilter(async (invocation, next) =>
            PrivateAccounts.IsOwner(Current(invocation.HttpContext)) ? await next(invocation) : Results.StatusCode(403));
        owner.MapGet("/administrators", (Func<HttpContext, Task<IResult>>)(async c =>
        {
            return Results.Ok((await accounts.List(c.RequestAborted))
                .Where(a => a.Role == PrivateAccounts.Admin).OrderByDescending(PrivateAccounts.IsOwner).ThenBy(a => a.DisplayName)
                .Select(AdministratorProfile).ToArray());
        }));
        owner.MapPost("/administrators", async (CreateAdministrator input, HttpContext c) =>
        {
            return Results.Ok(AdministratorProfile(await accounts.CreateAdmin(input, c.RequestAborted)));
        });
        owner.MapPut("/administrators/{id}/access", async (string id, AdministratorAccess input, HttpContext c) =>
        {
            var account = await accounts.SetAdminAccess(id, input.Active, c.RequestAborted);
            return account is null ? Results.NotFound() : Results.Ok(AdministratorProfile(account));
        });
        owner.MapGet("/preview-mail", async (HttpContext c) =>
        {
            if (mailbox is null) return Results.NotFound();
            return Results.Ok(await mailbox.ReadRecent(c.RequestAborted));
        });
        admin.MapGet("/recipients", (Func<HttpContext, Task<IResult>>)(async c => Results.Ok((await accounts.List(c.RequestAborted))
            .Where(a => a.Role == PrivateAccounts.Recipient).Select(AdminProfile).ToArray())));
        admin.MapPost("/recipients", async (CreateRecipient input, HttpContext c) =>
            await Change(async () => await accounts.Create(input, c.RequestAborted)));
        admin.MapPut("/recipients/{id}", async (string id, UpdateRecipient input, HttpContext c) =>
            await Change(() => accounts.Update(id, input, c.RequestAborted)));
        admin.MapPost("/recipients/{id}/invitation", async (string id, InvitationRequest input, HttpContext c) =>
        {
            if (input.RequestId == Guid.Empty || input.Subject is not { Length: > 0 and <= 200 }
                || string.IsNullOrWhiteSpace(input.Subject) || input.Subject.Any(char.IsControl)
                || input.Text is not { Length: > 0 and <= 8000 } || string.IsNullOrWhiteSpace(input.Text)
                || input.Format is not (null or "markdown"))
                return Results.Problem("Enter a subject and invitation message.", statusCode: 400);
            var ct = c.RequestAborted;
            var account = await accounts.FindRecipient(id, ct);
            if (account is null) return Results.NotFound();
            if (!account.Active) return Results.Problem("Allow this recipient to sign in before inviting them.", statusCode: 409);
            var published = await content.Published(ct);
            if (published?.Content.Season.Calendars.Any(calendar => calendar.RecipientId == id && calendar.Days.Values.Any(day => day.Blocks.Count > 0)) != true)
                return Results.Problem("Publish at least one door for this recipient before sending their invitation.", statusCode: 409);
            // The recipient address comes only from their saved account. Reusing a
            // request ID after a lost response cannot send the same invitation twice.
            var deliveryId = DeliveryCoordinator.Id("invitation", account.Id + "/" + input.RequestId);
            var html = RichText.Render(input.Text, input.Format, invitation: true);
            var state = await deliveries.Run(deliveryId, token => sender.Send(account.Email, input.Subject.Trim(), input.Text, deliveryId, token, html), ct);
            return Results.Ok(new { state });
        });
        admin.MapPost("/recipients/{id}/test-clock", async (string id, SetTestClock input, HttpContext c) =>
            await Change(() => accounts.SetClock(id, input, c.RequestAborted)));
        admin.MapPost("/recipients/{id}/reset", async (string id, EmptyRequest? _, HttpContext c) =>
            await Change(() => accounts.ResetTest(id, c.RequestAborted)));
        admin.MapPost("/recipients/{id}/revoke", async (string id, EmptyRequest? _, HttpContext c) =>
            await Change(() => accounts.Revoke(id, c.RequestAborted)));
        admin.MapGet("/recipients/{id}/progress", async (string id, bool? summary, HttpContext c) =>
            await accounts.FindRecipient(id, c.RequestAborted) is { } account
                ? Results.Ok(await calendars.AdminProgress(account, c.RequestAborted, summary == true)) : Results.NotFound());
        admin.MapGet("/poll-results", async (bool? includePractice, HttpContext c) =>
            Results.Ok(await calendars.AdminPollResults(includePractice == true, c.RequestAborted)));
        admin.MapGet("/season/versions", (Func<HttpContext, Task<IResult>>)(async c => Results.Ok(await content.Versions(c.RequestAborted))));
        admin.MapGet("/season/draft", (Func<HttpContext, Task<IResult>>)(async c => Results.Ok(await content.Draft(c.RequestAborted))));
        admin.MapPut("/season/draft", async (SaveDraftRequest input, HttpContext c) =>
            Results.Ok(await content.Save(input, c.RequestAborted)));
        admin.MapPatch("/season/draft", async (PatchDraftRequest input, HttpContext c) =>
            Results.Ok(await content.Patch(input, c.RequestAborted)));
        admin.MapPost("/season/publish", async (PublishDraftRequest input, bool? metadataOnly, HttpContext c) =>
        {
            var result = await content.Publish(input, c.RequestAborted);
            return metadataOnly == true
                ? Results.Ok(new DraftMetadata(result.Revision, result.PublishedRevision, result.FrozenDays))
                : Results.Ok(result);
        });
        admin.MapPost("/season/discard-recipient", async (DiscardRecipientDraftRequest input, HttpContext c) =>
            Results.Ok(await content.DiscardRecipientDraft(input, c.RequestAborted)));
        admin.MapPost("/format-preview", (RichTextPreviewRequest input) =>
            input.Text is { Length: <= 8000 }
                ? Results.Ok(new { html = RichText.Render(input.Text, "markdown", invitation: input.Invitation) })
                : Results.Problem("Text must be 8000 characters or fewer.", statusCode: 400));
        admin.MapPost("/season/preview", async (PreviewRequest input, HttpContext c) =>
            await content.Preview(input, c.RequestAborted) is { } preview ? Results.Ok(preview) : Results.NotFound());
        admin.MapPost("/media", (Func<HttpContext, Task<IResult>>)(async c =>
            Results.Ok(new { mediaId = await media.Upload(c.Request, c.RequestAborted) })));
        admin.MapGet("/media/{id}", async (string id, HttpContext c) => PhotoResult(await media.Read(id, c.RequestAborted)));

        Task<IResult> WithMutableDay(int year, int day, HttpContext context, Func<PrivateDayContext, Task<IResult>> action) =>
            content.WithPublicationLock(() => WithDay(year, day, context, action), context.RequestAborted);

        async Task<IResult> WithDay(int year, int day, HttpContext context, Func<PrivateDayContext, Task<IResult>> action)
        {
            var account = Current(context);
            if (year != options.Year || day is < 1 or > 24) return Results.NotFound();
            if (!calendars.Available(account, year, day)) return Results.Problem("This door is not available.", statusCode: 423);
            var definition = await calendars.Day(account, year, day, context.RequestAborted);
            if (definition is null) return Results.NotFound();
            if (definition.Definition.Blocks.Count == 0) return Results.Problem("Your surprise is not quite ready. Please check back soon.", statusCode: 423);
            return await action(definition);
        }

        static object AdminProfile(Account a) => new { a.Id, a.Email, a.DisplayName, a.TimeZone, a.Active, a.IsTest, a.TestNow, a.AutomaticEmail, a.ProgressVersion, a.ProfileRevision };
        static object AdministratorProfile(Account a) => new { a.Id, a.Email, a.DisplayName, a.Active, isOwner = PrivateAccounts.IsOwner(a) };
        static IResult PhotoResult(StoredPhoto? photo) => photo is null ? Results.NotFound() : Results.File(photo.Bytes, photo.ContentType);
        static async Task<IResult> Change(Func<Task<Account?>> action)
        {
            var result = await action();
            return result is null ? Results.NotFound() : Results.Ok(AdminProfile(result));
        }
    }
}
