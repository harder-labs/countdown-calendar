using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DayDropCal.Api.Private;
using DayDropCal.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace DayDropCal.Tests;

public sealed class PrivateIntegrationTests
{
    public static bool HasAzurite => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COUNTDOWN_BLOB_TEST_CONNECTION"));
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Factory(string mailbox, TestClock clock) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            var settings = new Dictionary<string, string?>
            {
                ["Calendar:Mode"] = "PrivateTest", ["Calendar:PublicOrigin"] = "http://localhost", ["Calendar:Year"] = "2026",
                ["Calendar:AdminEmail"] = "admin@example.test", ["Storage:ConnectionString"] = Environment.GetEnvironmentVariable("COUNTDOWN_BLOB_TEST_CONNECTION"),
                ["Email:TestMailbox"] = mailbox
            };
            foreach (var setting in settings) builder.UseSetting(setting.Key, setting.Value);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
            builder.ConfigureServices(services => { services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(clock); });
        }
    }

    [Fact(Skip = "Start a disposable Azurite instance and set COUNTDOWN_BLOB_TEST_CONNECTION.", SkipUnless = nameof(HasAzurite))]
    public async Task PrivateAuthenticationAndCalendarStateSurviveConcurrencyAndRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var mailbox = Path.Combine(Path.GetTempPath(), "countdown-mail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(mailbox);
        var clock = new TestClock();
        try
        {
            await using var factory = new Factory(mailbox, clock);
            var admin1 = factory.CreateClient(); var admin2 = factory.CreateClient();
            var anon = factory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/me", ct)).StatusCode);
            var initialWelcome = await Json(await anon.GetAsync("/api/welcome", ct));
            Assert.Equal(WelcomePage.Default.Heading, initialWelcome.GetProperty("heading").GetString());
            Assert.Equal(2, initialWelcome.EnumerateObject().Count());
            Assert.Equal(HttpStatusCode.NotFound, (await Post(anon, "/api/demo/reset", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await Post(anon, "/api/auth/request-link", new { email = "unknown@example.test", purpose = "recipient" })).StatusCode);
            Assert.Empty(Directory.GetFiles(mailbox));
            await RequestLink(anon, "admin@example.test", "admin");
            var adminToken = Token(mailbox, "admin@example.test");
            var attempts = await Task.WhenAll(Post(admin1, "/api/auth/exchange", new { token = adminToken, purpose = "admin" }),
                Post(admin2, "/api/auth/exchange", new { token = adminToken, purpose = "admin" }));
            Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.Unauthorized);
            var admin = attempts[0].IsSuccessStatusCode ? admin1 : admin2;
            Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/admin/me", ct)).StatusCode);
            var ownerMe = await Json(await admin.GetAsync("/api/admin/me", ct));
            Assert.True(ownerMe.GetProperty("isOwner").GetBoolean());
            var ownerId = ownerMe.GetProperty("id").GetString()!;
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/admin/administrators", ct)).StatusCode);
            Assert.Single((await Json(await admin.GetAsync("/api/admin/administrators", ct))).EnumerateArray());
            Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, $"/api/admin/administrators/{ownerId}/access", new { active = false })).StatusCode);
            var initialAdminWelcome = await Json(await admin.GetAsync("/api/admin/welcome", ct));
            Assert.Equal(CalendarHero.Default.Title, initialAdminWelcome.GetProperty("hero").GetProperty("title").GetString());
            var customWelcome = new WelcomePage("Welcome to a fictional calendar", "Sign in with your email.", new("Fictional private tagline", "Our fictional", "Countdown", "Fictional private description"));
            Assert.Equal(HttpStatusCode.Unauthorized, (await Put(anon, "/api/admin/welcome", customWelcome)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(admin, "/api/admin/welcome", customWelcome with { Heading = "" })).StatusCode);
            var savedWelcome = await Json(await Put(admin, "/api/admin/welcome", customWelcome));
            Assert.Equal(customWelcome.Hero!.Title, savedWelcome.GetProperty("hero").GetProperty("title").GetString());
            var publicWelcome = await Json(await anon.GetAsync("/api/welcome", ct));
            Assert.Equal(customWelcome.Heading, publicWelcome.GetProperty("heading").GetString());
            Assert.Equal(customWelcome.Message, publicWelcome.GetProperty("message").GetString());
            Assert.Equal(2, publicWelcome.EnumerateObject().Count());
            var formatting = await Json(await Post(admin, "/api/admin/format-preview", new { text = "**Hello**\n\n<script>alert(1)</script>" }));
            var formatted = formatting.GetProperty("html").GetString()!;
            Assert.Contains("<strong>Hello</strong>", formatted);
            Assert.DoesNotContain("<script>", formatted);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(anon, "/api/admin/format-preview", new { text = "test" })).StatusCode);
            Assert.Equal(0, (await Json(await admin.GetAsync("/api/admin/recipients", ct))).GetArrayLength());

            var a = await Json(await Post(admin, "/api/admin/recipients", new { email = "alice@example.test", displayName = "Alice", timeZone = "America/Chicago", isTest = false }));
            var b = await Json(await Post(admin, "/api/admin/recipients", new { email = "bob@example.test", displayName = "Bob Test", timeZone = "Pacific/Kiritimati", isTest = true, testNow = "2026-12-01T00:00:00Z" }));
            var aId = a.GetProperty("id").GetString()!; var bId = b.GetProperty("id").GetString()!;
            Assert.Equal(2, (await Json(await admin.GetAsync("/api/admin/recipients", ct))).GetArrayLength());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/recipients", new { email = "alice@example.test", displayName = "Duplicate", timeZone = "UTC" })).StatusCode);
            var invitation = new { requestId = Guid.NewGuid(), subject = "A fictional invitation", text = "Hi Alice! **Your calendar is ready.**\n\nhttps://example.test/calendar\n\n[Unsafe](javascript:alert(1))", format = "markdown" };
            var invitationPath = $"/api/admin/recipients/{aId}/invitation";
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(anon, invitationPath, invitation)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, invitationPath, invitation)).StatusCode);
            Assert.Empty(Directory.GetFiles(mailbox, "invitation-*.json"));
            var blobs = factory.Services.GetRequiredService<BlobDocuments>();
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aC8sAAAAASUVORK5CYII=");
            var uploaded = await Json(await Upload(admin, png));
            var mediaId = uploaded.GetProperty("mediaId").GetString()!;
            Assert.Equal(HttpStatusCode.Unauthorized, (await Upload(anon, png)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Upload(admin, [1, 2, 3])).StatusCode);
            var adminPhoto = await admin.GetAsync("/api/admin/media/" + mediaId, ct);
            Assert.Equal("image/png", adminPhoto.Content.Headers.ContentType?.MediaType);
            Assert.Equal(png, await adminPhoto.Content.ReadAsByteArrayAsync(ct));
            var season = new Season(1, 2026, [MakeCalendar(aId, "Alice", mediaId), MakeCalendar(bId, "Bob")]);
            SeasonValidator.Validate(season);
            var gifts = new Dictionary<string, GiftAssignment>
            {
                ["gift-" + aId] = new(aId, new DateOnly(2026, 12, 3), "gift", "ALICE-FICTIONAL"),
                ["gift-" + bId] = new(bId, new DateOnly(2026, 12, 3), "gift", "BOB-FICTIONAL")
            };
            var publication = new SeasonPublication(season, gifts);
            Assert.True(await blobs.Write("content", "2026/publication.json", publication, ct: ct));
            Assert.False(await blobs.Write("content", "2026/publication.json", publication, ct: ct));

            var alice = factory.CreateClient(); var bob = factory.CreateClient();
            await RequestLink(alice, "alice@example.test", "recipient", "/years/2026/days/3");
            var aliceToken = Token(mailbox, "alice@example.test");
            var wrongRole = await Post(alice, "/api/auth/exchange", new { token = aliceToken, purpose = "admin" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrongRole.StatusCode);
            var aLogin = await Post(alice, "/api/auth/exchange", new { token = aliceToken, purpose = "recipient" });
            Assert.Equal("/years/2026/days/3", (await Json(aLogin)).GetProperty("returnPath").GetString());
            var aCookie = aLogin.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
            await RequestLink(bob, "bob@example.test", "recipient");
            var bLogin = await Post(bob, "/api/auth/exchange", new { token = Token(mailbox, "bob@example.test"), purpose = "recipient" });
            Assert.Equal(HttpStatusCode.OK, bLogin.StatusCode);
            // One email can be a recipient and an administrator independently.
            var newAdmin = await Json(await Post(admin, "/api/admin/administrators", new { email = "bob@example.test", displayName = "Bob Administrator" }));
            var coAdminId = newAdmin.GetProperty("id").GetString()!;
            Assert.NotEqual(bId, coAdminId);
            Assert.False(newAdmin.GetProperty("isOwner").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/administrators", new { email = "bob@example.test", displayName = "Duplicate" })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/administrators", new { email = "admin@example.test", displayName = "Duplicate owner" })).StatusCode);
            var coAdmin = factory.CreateClient();
            await RequestLink(coAdmin, "bob@example.test", "admin");
            var coAdminToken = Token(mailbox, "bob@example.test");
            Assert.Equal(HttpStatusCode.OK, (await Post(coAdmin, "/api/auth/exchange", new { token = coAdminToken, purpose = "admin" })).StatusCode);
            var coAdminMe = await Json(await coAdmin.GetAsync("/api/admin/me", ct));
            Assert.Equal(coAdminId, coAdminMe.GetProperty("id").GetString());
            Assert.False(coAdminMe.GetProperty("isOwner").GetBoolean());
            Assert.Equal(HttpStatusCode.Unauthorized, (await coAdmin.GetAsync("/api/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await coAdmin.GetAsync("/api/admin/administrators", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await coAdmin.GetAsync("/api/admin/preview-mail", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Put(admin, $"/api/admin/administrators/{bId}/access", new {active = false})).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Post(coAdmin, "/api/admin/administrators", new { email = "other@example.test", displayName = "Not allowed" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Put(coAdmin, $"/api/admin/administrators/{ownerId}/access", new { active = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await bob.GetAsync("/api/admin/administrators", ct)).StatusCode);

            // Welcome and recipient edits have their own versions so unrelated sign-ins
            // do not conflict, but stale writes from another device cannot overwrite.
            var welcomeA = await Json(await admin.GetAsync("/api/admin/welcome", ct));
            var welcomeRevision = welcomeA.GetProperty("revision").GetString();
            var coWelcome = await Json(await Put(coAdmin, "/api/admin/welcome", new WelcomeSettings(customWelcome.Heading, "Co-admin message", customWelcome.Hero, welcomeRevision)));
            Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, "/api/admin/welcome", new WelcomeSettings(customWelcome.Heading, "Stale message", customWelcome.Hero, welcomeRevision))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(admin, "/api/admin/welcome", new WelcomeSettings(customWelcome.Heading, customWelcome.Message, customWelcome.Hero, coWelcome.GetProperty("revision").GetString()))).StatusCode);
            var updatedBob = await Json(await Put(coAdmin, $"/api/admin/recipients/{bId}", new UpdateRecipient("Bob revised", "Pacific/Kiritimati", true, true, 0)));
            Assert.Equal(1, updatedBob.GetProperty("profileRevision").GetInt32());
            Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, $"/api/admin/recipients/{bId}", new UpdateRecipient("Stale Bob", "Pacific/Kiritimati", true, true, 0))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(admin, $"/api/admin/recipients/{bId}", new UpdateRecipient("Bob Test", "Pacific/Kiritimati", true, true, 1))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Put(alice, "/api/admin/welcome", customWelcome)).StatusCode);
            Assert.Equal(customWelcome.Hero!.Title, (await Json(await alice.GetAsync("/api/me", ct))).GetProperty("calendarHero").GetProperty("title").GetString());
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(alice, invitationPath, invitation)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, invitationPath, new { requestId = Guid.Empty, subject = invitation.subject, text = invitation.text, format = "markdown" })).StatusCode);
            var inviteResult = await Json(await Post(admin, invitationPath, invitation));
            Assert.Equal("sent", inviteResult.GetProperty("state").GetString());
            Assert.Equal("sent", (await Json(await Post(admin, invitationPath, invitation))).GetProperty("state").GetString());
            using (var inviteMail = JsonDocument.Parse(await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(mailbox, "invitation-*.json")), ct)))
            {
                var mail = inviteMail.RootElement;
                Assert.Equal("alice@example.test", mail.GetProperty("email").GetString());
                Assert.Equal(invitation.subject, mail.GetProperty("subject").GetString());
                Assert.Equal(invitation.text, mail.GetProperty("text").GetString());
                var html = mail.GetProperty("html").GetString()!;
                Assert.Contains("<strong>Your calendar is ready.</strong>", html);
                Assert.Contains("href=\"https://example.test/calendar\"", html);
                Assert.DoesNotContain("href=\"javascript:", html);
            }
            var invitePreview = await Json(await Post(admin, "/api/admin/format-preview", new { text = invitation.text, invitation = true }));
            Assert.Contains("href=\"https://example.test/calendar\"", invitePreview.GetProperty("html").GetString());
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/admin/recipients", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Locked, (await bob.GetAsync("/api/years/2026/days/3", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, $"/api/admin/recipients/{aId}/test-clock", new { testNow = "2026-12-24T00:00:00Z" })).StatusCode);
            var ownA = await (await alice.GetAsync("/api/years/2026/days/1", ct)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            var ownB = await (await bob.GetAsync("/api/years/2026/days/1", ct)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("Alice-only", ownA); Assert.DoesNotContain("Bob-only", ownA);
            Assert.Contains("Bob-only", ownB); Assert.DoesNotContain("Alice-only", ownB);
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/admin/media/" + mediaId, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/admin/season/draft", ct)).StatusCode);

            // Draft updates are isolated from recipients and require a current ETag.
            var draft = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var publishedRevision = draft.GetProperty("publishedRevision").GetString();
            var copyDays = season.Calendars[1].Days.ToDictionary();
            copyDays[new DateOnly(2026, 12, 1)] = new([new MessageDefinition("note", null, "**Bob draft**", "markdown")]);
            var edited = season with { Calendars = [season.Calendars[0], season.Calendars[1] with { Days = copyDays }] };
            var patch = new PatchDraftRequest(null, [], [new DraftDayChange(bId, 1, copyDays[new DateOnly(2026, 12, 1)])], new());
            Assert.Equal(HttpStatusCode.Unauthorized, (await Patch(alice, "/api/admin/season/draft", patch)).StatusCode);
            var metadata = await Json(await Patch(admin, "/api/admin/season/draft", patch));
            Assert.False(metadata.TryGetProperty("content", out _));
            var revision = metadata.GetProperty("revision").GetString();
            var saved = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            Assert.Equal(revision, saved.GetProperty("revision").GetString());
            Assert.Contains("Bob draft", saved.GetRawText());
            Assert.Contains("Alice-only", saved.GetRawText());
            Assert.Equal(HttpStatusCode.Conflict, (await Patch(coAdmin, "/api/admin/season/draft", patch)).StatusCode);
            var versions = await Json(await coAdmin.GetAsync("/api/admin/season/versions", ct));
            Assert.Equal(revision, versions.GetProperty("revision").GetString());
            Assert.Equal(publishedRevision, versions.GetProperty("publishedRevision").GetString());
            var content = factory.Services.GetRequiredService<PrivateContent>();
            Assert.Same((await content.Published(ct))!.Content, (await content.Published(ct))!.Content);
            var repeated = await Json(await Put(admin, "/api/admin/season/draft", new { content = new SeasonPublication(edited, gifts), revision = (string?)null }));
            Assert.Equal(revision, repeated.GetProperty("revision").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, "/api/admin/season/draft", new { content = new SeasonPublication(season, gifts), revision = (string?)null })).StatusCode);
            Assert.Contains("Bob-only", await bob.GetStringAsync("/api/years/2026/days/1", ct));
            var preview = await (await Post(admin, "/api/admin/season/preview", new { recipientId = aId, day = 3, completed = new[] { "puzzle" }, sentEmails = new[] { "mail" } })).Content.ReadAsStringAsync(ct);
            Assert.Contains("Alice-after-email", preview);
            Assert.DoesNotContain("Alice-after-video", preview);
            var videoPreview = await (await Post(admin, "/api/admin/season/preview", new { recipientId = aId, day = 3, completed = new[] { "puzzle" }, startedVideos = new[] { "video" } })).Content.ReadAsStringAsync(ct);
            Assert.Contains("Alice-after-video", videoPreview);
            Assert.Contains("/api/admin/media/", preview);
            Assert.DoesNotContain("ALICE-FICTIONAL", preview);
            // Unsaved-door preview never writes the season or recipient progress.
            var unsavedDoor = new DayDefinition([new MessageDefinition("note", null, "An unsaved fictional preview message")]);
            var unsavedRequest = new { recipientId = aId, day = 3, definition = unsavedDoor, completed = Array.Empty<string>(), sentEmails = Array.Empty<string>() };
            var inline = await Post(admin, "/api/admin/season/preview", unsavedRequest);
            Assert.Equal(HttpStatusCode.OK, inline.StatusCode);
            Assert.Contains("An unsaved fictional preview message", await inline.Content.ReadAsStringAsync(ct));
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(alice, "/api/admin/season/preview", unsavedRequest)).StatusCode);
            Assert.Equal(revision, (await Json(await admin.GetAsync("/api/admin/season/draft", ct))).GetProperty("revision").GetString());
            var invalidPreview = await Post(admin, "/api/admin/season/preview", new { recipientId = aId, day = 3, definition = new DayDefinition([new MessageDefinition("note", null, "")]) });
            Assert.Equal(HttpStatusCode.BadRequest, invalidPreview.StatusCode);

            Assert.Empty(Directory.GetFiles(mailbox, "content-*.json"));
            Assert.Null(await blobs.Read<DayProgress>("state", $"progress/{aId}/2026/0/03.json", ct));
            // December 2 and 3 are already available, but have not been opened.
            // The administrator can correct both their content and a gift code.
            var changedGift = gifts["gift-" + aId] with { Code = "CHANGED-FICTIONAL" };
            var availablePatch = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(revision, [],
                [new DraftDayChange(aId, 2, new DayDefinition([new MessageDefinition("note", null, "Alice available correction")]))],
                new() { ["gift-" + aId] = changedGift })));
            Assert.DoesNotContain(2, availablePatch.GetProperty("frozenDays").GetProperty(aId).EnumerateArray().Select(n => n.GetInt32()));
            var availableRevision = availablePatch.GetProperty("revision").GetString();
            var availablePublish = await Json(await Post(admin, "/api/admin/season/publish", new { revision = availableRevision, publishedRevision }));
            Assert.Contains("Alice available correction", await alice.GetStringAsync("/api/years/2026/days/2", ct));
            Assert.Equal(changedGift, (await blobs.Read<SeasonPublication>("content", "2026/publication.json", ct))!.Value.Gifts["gift-" + aId]);
            // Restore the original unopened content before continuing this fixture.
            saved = await Json(await Put(admin, "/api/admin/season/draft", new { content = new SeasonPublication(edited, gifts), revision = availableRevision }));
            revision = saved.GetProperty("revision").GetString();
            var restoredPublication = await Json(await Post(admin, "/api/admin/season/publish", new { revision, publishedRevision = availablePublish.GetProperty("publishedRevision").GetString() }));
            publishedRevision = restoredPublication.GetProperty("publishedRevision").GetString();
            Assert.Equal(HttpStatusCode.OK, (await Post(alice, "/api/years/2026/days/1/open", new { })).StatusCode);
            var openedDays = season.Calendars[0].Days.ToDictionary();
            openedDays[new DateOnly(2026, 12, 1)] = new([new MessageDefinition("note", null, "Corrected after opening")]);
            var openedEdit = edited with { Calendars = [edited.Calendars[0] with { Days = openedDays }, edited.Calendars[1]] };
            var editedDraft = await Json(await Put(admin, "/api/admin/season/draft", new { content = new SeasonPublication(openedEdit, gifts), revision }));
            var openedRevision = editedDraft.GetProperty("revision").GetString();
            Assert.Empty(editedDraft.GetProperty("frozenDays").GetProperty(aId).EnumerateArray());
            var editedPublication = await Json(await Post(admin, "/api/admin/season/publish", new { revision = openedRevision, publishedRevision }));
            Assert.Contains("Corrected after opening", await alice.GetStringAsync("/api/years/2026/days/1", ct));
            Assert.Equal("opened", (await Json(await alice.GetAsync("/api/years/2026/days/1", ct))).GetProperty("state").GetString());
            publishedRevision = editedPublication.GetProperty("publishedRevision").GetString();
            saved = await Json(await Put(admin, "/api/admin/season/draft", new { content = new SeasonPublication(edited, gifts), revision = openedRevision }));
            revision = saved.GetProperty("revision").GetString();
            var compactPublish = await Json(await Post(admin, "/api/admin/season/publish?metadataOnly=true", new { revision, publishedRevision }));
            Assert.False(compactPublish.TryGetProperty("content", out _));
            Assert.Equal(revision, compactPublish.GetProperty("revision").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/season/publish", new { revision, publishedRevision })).StatusCode);
            Assert.NotNull(await blobs.Read<SeasonPublication>("content", "2026/publication.json", ct));
            // Progressive authoring: future empty and filled doors have identical recipient summaries.
            var bobBefore = await bob.GetStringAsync("/api/years/2026/calendar", ct);
            copyDays[new DateOnly(2026, 12, 24)] = new([]);
            var partial = new SeasonPublication(edited, gifts);
            var current = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            saved = await Json(await Put(admin, "/api/admin/season/draft", new { content = partial, revision = current.GetProperty("revision").GetString() }));
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/admin/season/publish", new { revision = saved.GetProperty("revision").GetString(), publishedRevision = current.GetProperty("publishedRevision").GetString() })).StatusCode);
            Assert.Equal(bobBefore, await bob.GetStringAsync("/api/years/2026/calendar", ct));
            Assert.Equal(HttpStatusCode.Locked, (await bob.GetAsync("/api/years/2026/days/24", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/test-clock", new { testNow = "2026-12-24T00:00:00Z" })).StatusCode);
            var notReady = await Post(bob, "/api/years/2026/days/24/open", new { });
            Assert.Equal(HttpStatusCode.Locked, notReady.StatusCode);
            Assert.Contains("not quite ready", await notReady.Content.ReadAsStringAsync(ct));
            Assert.Null(await blobs.Read<DayProgress>("state", $"progress/{bId}/2026/0/24.json", ct));
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/test-clock", new { testNow = "2026-12-01T00:00:00Z" })).StatusCode);
            current = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            copyDays[new DateOnly(2026, 12, 24)] = new([new MessageDefinition("note", null, "A newly authored future surprise")]);
            saved = await Json(await Put(admin, "/api/admin/season/draft", new { content = new SeasonPublication(edited, gifts), revision = current.GetProperty("revision").GetString() }));
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/admin/season/publish", new { revision = saved.GetProperty("revision").GetString(), publishedRevision = current.GetProperty("publishedRevision").GetString() })).StatusCode);
            Assert.Equal(bobBefore, await bob.GetStringAsync("/api/years/2026/calendar", ct));
            Assert.Equal(HttpStatusCode.Locked, (await bob.GetAsync("/api/years/2026/days/24", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/test-clock", new { testNow = "2026-12-24T00:00:00Z" })).StatusCode);
            Assert.Contains("A newly authored future surprise", await bob.GetStringAsync("/api/years/2026/days/24", ct));
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/test-clock", new { testNow = "2026-12-01T00:00:00Z" })).StatusCode);
            var newBob = await Json(await bob.GetAsync("/api/years/2026/days/1", ct));
            Assert.Contains("<strong>Bob draft</strong>", newBob.GetProperty("blocks")[0].GetProperty("html").GetString());

            const string day = "/api/years/2026/days/3";
            var opened = await (await Post(alice, day + "/open", new { })).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain("ALICE-FICTIONAL", opened);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(alice, day + "/videos/video/started", new { })).StatusCode);
            Assert.DoesNotContain("acceptedAnswers", opened);
            Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync(day + "/blocks/photo/media/0", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Locked, (await alice.GetAsync("/api/years/2026/days/6/blocks/photo/media/0", ct)).StatusCode);
            var attempt = new { requestId = Guid.NewGuid(), textAnswer = "snowflkae!" };
            var concurrent = await Task.WhenAll(Post(alice, day + "/challenges/puzzle/attempts", attempt), Post(alice, day + "/challenges/puzzle/attempts", attempt));
            Assert.All(concurrent, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var reveal = await alice.GetStringAsync(day, ct);
            Assert.Contains("ALICE-FICTIONAL", reveal); Assert.DoesNotContain("BOB-FICTIONAL", reveal); Assert.Contains("Alice-after-email", reveal);
            Assert.DoesNotContain("Alice-after-video", reveal);
            var videoStarts = await Task.WhenAll(Post(alice, day + "/videos/video/started", new { }), Post(alice, day + "/videos/video/started", new { }));
            Assert.All(videoStarts, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            Assert.Contains("Alice-after-video", await alice.GetStringAsync(day, ct));
            Assert.DoesNotContain("demoEmailSubject", reveal);
            Assert.DoesNotContain("demoEmailText", reveal);
            Assert.DoesNotContain(mediaId, reveal);
            var unlockedPhoto = await alice.GetAsync(day + "/blocks/photo/media/0", ct);
            Assert.Equal(HttpStatusCode.OK, unlockedPhoto.StatusCode);
            Assert.Equal(png, await unlockedPhoto.Content.ReadAsByteArrayAsync(ct));
            Assert.Equal("no-store", unlockedPhoto.Headers.CacheControl?.ToString());
            Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync(day + "/blocks/gallery/media/1", ct)).StatusCode);
            Assert.Single(Directory.GetFiles(mailbox, "content-*.json"));
            var progress = (await blobs.Read<DayProgress>("state", $"progress/{aId}/2026/0/03.json", ct))!.Value;
            Assert.Single(progress.Challenges["puzzle"].Outcomes);
            Assert.Single(progress.SentEmailBlocks);
            Assert.Contains("video", progress.StartedVideoBlocks);
            var deliveryKey = Assert.Single(await blobs.Keys("state", "deliveries/content-", ct));
            var delivery = (await blobs.Read<EmailDelivery>("state", deliveryKey, ct))!.Value;
            Assert.Equal(1, delivery.Attempts);
            Assert.Equal("sent", delivery.State);
            var giftSends = await Task.WhenAll(Post(alice, day + "/gifts/gift/send", new { }), Post(alice, day + "/gifts/gift/send", null));
            Assert.All(giftSends, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Single(Directory.GetFiles(mailbox, "gift-*.json"));
            var openedSnapshot = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var badGiftPatch = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(
                openedSnapshot.GetProperty("revision").GetString(), [], [], new() { ["gift-" + aId] = changedGift })));
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/admin/season/publish", new {
                revision = badGiftPatch.GetProperty("revision").GetString(), publishedRevision = openedSnapshot.GetProperty("publishedRevision").GetString()
            })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(
                badGiftPatch.GetProperty("revision").GetString(), [], [], new() { ["gift-" + aId] = gifts["gift-" + aId] }))).StatusCode);

            var coordinator = factory.Services.GetRequiredService<DeliveryCoordinator>();
            var retryId = DeliveryCoordinator.Id("test", "retry");
            var sends = 0;
            Assert.Equal("pending", await coordinator.Run(retryId, _ => { sends++; throw new HttpRequestException(); }, ct));
            Assert.Equal("pending", await coordinator.Run(retryId, _ => { sends++; return Task.CompletedTask; }, ct));
            Assert.Equal(1, sends);
            clock.Now = clock.Now.AddMinutes(3);
            Assert.Equal("sent", await coordinator.Run(retryId, _ => { sends++; return Task.CompletedTask; }, ct));
            Assert.Equal("sent", await coordinator.Run(retryId, _ => { sends++; return Task.CompletedTask; }, ct));
            Assert.Equal(2, sends);

            var adminProgress = await Json(await admin.GetAsync($"/api/admin/recipients/{aId}/progress", ct));
            Assert.True(adminProgress.GetProperty("days")[2].GetProperty("opened").GetBoolean());
            Assert.Equal(1, adminProgress.GetProperty("days")[2].GetProperty("completedChallenges").GetInt32());
            var summary = await Json(await admin.GetAsync($"/api/admin/recipients/{aId}/progress?summary=true", ct));
            Assert.False(summary.TryGetProperty("days", out _));
            Assert.Equal(adminProgress.GetProperty("days").EnumerateArray().Count(d=>d.GetProperty("opened").GetBoolean()), summary.GetProperty("openedDays").GetInt32());
            Assert.Equal(adminProgress.GetProperty("days").EnumerateArray().Sum(d=>d.GetProperty("completedChallenges").GetInt32()), summary.GetProperty("completedChallenges").GetInt32());

            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/test-clock", new { testNow = "2026-12-03T00:00:00Z" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(bob, "/api/preferences/email", new { automaticEmail = false })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(bob, day + "/open", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(day + "/blocks/photo/media/0", ct)).StatusCode);
            var bobAttempt = await (await Post(bob, day + "/challenges/puzzle/attempts", new { requestId = Guid.NewGuid(), textAnswer = "snowflake" })).Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain("Bob-after-email", bobAttempt);
            var manualEmail = await (await Post(bob, day + "/emails/mail/send", null)).Content.ReadAsStringAsync(ct);
            Assert.Contains("Bob-after-email", manualEmail);
            Assert.DoesNotContain("ALICE-FICTIONAL", manualEmail);
            // Saved poll selections are visible only to administrators; practice
            // votes remain separate and disappear when practice progress resets.
            const string pollResults = "/api/admin/poll-results";
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(pollResults, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync(pollResults, ct)).StatusCode);
            var pendingPoll = Assert.Single((await Json(await admin.GetAsync(pollResults, ct))).EnumerateArray());
            Assert.Equal("Favorite winter snack?", pendingPoll.GetProperty("prompt").GetString());
            Assert.False(pendingPoll.GetProperty("responses")[0].TryGetProperty("choiceIndex", out var pendingChoice) && pendingChoice.ValueKind != JsonValueKind.Null);
            Assert.Equal(HttpStatusCode.OK, (await Post(alice, day + "/challenges/poll/attempts", new { requestId = Guid.NewGuid(), choiceId = "cocoa" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(bob, day + "/challenges/poll/attempts", new { requestId = Guid.NewGuid(), choiceId = "tea" })).StatusCode);
            // A second submission must not change the original vote.
            Assert.Equal(HttpStatusCode.OK, (await Post(alice, day + "/challenges/poll/attempts", new { requestId = Guid.NewGuid(), choiceId = "tea" })).StatusCode);
            var pollResponse = await coAdmin.GetAsync(pollResults, ct);
            Assert.Equal("no-store", pollResponse.Headers.CacheControl?.ToString());
            var livePoll = Assert.Single((await Json(pollResponse)).EnumerateArray());
            Assert.False(livePoll.GetProperty("isPractice").GetBoolean());
            Assert.Equal(1, livePoll.GetProperty("responses")[0].GetProperty("choiceIndex").GetInt32());
            var withPractice = await Json(await admin.GetAsync(pollResults + "?includePractice=true", ct));
            Assert.Equal(2, withPractice.GetArrayLength());
            Assert.Equal(0, withPractice[1].GetProperty("responses")[0].GetProperty("choiceIndex").GetInt32());
            Assert.DoesNotContain("ALICE-FICTIONAL", withPractice.GetRawText());
            Assert.DoesNotContain("@example.test", withPractice.GetRawText());

            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/reset", null)).StatusCode);
            Assert.Equal("available", (await Json(await bob.GetAsync(day, ct))).GetProperty("state").GetString());
            Assert.Equal("opened", (await Json(await alice.GetAsync(day, ct))).GetProperty("state").GetString());

            var resetPolls = await Json(await admin.GetAsync(pollResults + "?includePractice=true", ct));
            Assert.False(resetPolls[1].GetProperty("responses")[0].TryGetProperty("choiceIndex", out var resetChoice) && resetChoice.ValueKind != JsonValueKind.Null);

            // A copied poll with fresh block and choice IDs is counted together
            // with the original. Only published polls, not draft edits, count.
            var third = await Json(await Post(admin, "/api/admin/recipients", new { email = "carol@example.test", displayName = "Carol", timeZone = "UTC" }));
            var thirdId = third.GetProperty("id").GetString()!;
            var thirdDays = Enumerable.Range(1, 24).ToDictionary(n => new DateOnly(2026, 12, n), n => new DayDefinition([]));
            thirdDays[new DateOnly(2026, 12, 3)] = new([new PollDefinition("copied-poll", null, "Favorite winter snack?", [new("new-tea", "Tea"), new("new-cocoa", "Cocoa")])]);
            var publishedNow = (await content.Published(ct))!.Content;
            var thirdPublication = publishedNow with { Season = publishedNow.Season with { Calendars = [..publishedNow.Season.Calendars, new CalendarDefinition(thirdId, thirdDays)] } };
            var beforeThird = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var thirdSaved = await Json(await Put(admin, "/api/admin/season/draft", new { content = thirdPublication, revision = beforeThird.GetProperty("revision").GetString() }));
            Assert.Single((await Json(await admin.GetAsync(pollResults, ct)))[0].GetProperty("responses").EnumerateArray());
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/admin/season/publish", new { revision = thirdSaved.GetProperty("revision").GetString(), publishedRevision = beforeThird.GetProperty("publishedRevision").GetString() })).StatusCode);
            var carol = factory.CreateClient();
            await RequestLink(carol, "carol@example.test", "recipient");
            Assert.Equal(HttpStatusCode.OK, (await Post(carol, "/api/auth/exchange", new { token = Token(mailbox, "carol@example.test"), purpose = "recipient" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(carol, day + "/open", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(carol, day + "/challenges/copied-poll/attempts", new { requestId = Guid.NewGuid(), choiceId = "new-tea" })).StatusCode);
            var combined = Assert.Single((await Json(await admin.GetAsync(pollResults, ct))).EnumerateArray());
            Assert.Equal(new[] { 0, 1 }, combined.GetProperty("responses").EnumerateArray().Select(r => r.GetProperty("choiceIndex").GetInt32()).Order().ToArray());
            Assert.Equal(new[] { "Alice", "Carol" }, combined.GetProperty("responses").EnumerateArray().Select(r => r.GetProperty("displayName").GetString()).Order().ToArray());

            // Correct a message and add a surprise after a recipient has
            // answered a poll, started a video and received a gift/email.
            var editSnapshot = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var currentPublication = (await content.Published(ct))!.Content;
            var currentDoor = currentPublication.Season.Calendars.Single(c => c.RecipientId == aId).Days[new DateOnly(2026, 12, 3)];
            var amendedDoor = new DayDefinition([..currentDoor.Blocks, new MessageDefinition("new-note", null, "A late addition")]);
            var openedPatch = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(editSnapshot.GetProperty("revision").GetString(), [], [new DraftDayChange(aId, 3, amendedDoor)], new())));
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/admin/season/publish", new { revision = openedPatch.GetProperty("revision").GetString(), publishedRevision = editSnapshot.GetProperty("publishedRevision").GetString() })).StatusCode);
            var reopened = await Json(await Post(alice, day + "/open", new { }));
            Assert.Contains("A late addition", reopened.GetRawText());
            Assert.Contains("ALICE-FICTIONAL", reopened.GetRawText());
            Assert.Equal("cocoa", reopened.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("id").GetString() == "poll").GetProperty("selectedChoice").GetString());
            var beforeBadEdit = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var changedPoll = new DayDefinition(amendedDoor.Blocks.Select(b => b is PollDefinition p ? p with { Prompt = "A different question" } : b).ToArray());
            var rejected = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(beforeBadEdit.GetProperty("revision").GetString(), [], [new DraftDayChange(aId, 3, changedPoll)], new())));
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/admin/season/publish", new { revision = rejected.GetProperty("revision").GetString(), publishedRevision = beforeBadEdit.GetProperty("publishedRevision").GetString() })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(rejected.GetProperty("revision").GetString(), [], [new DraftDayChange(aId, 3, amendedDoor)], new()))).StatusCode);

            // Give a recipient who used all five attempts another chance,
            // without resetting the door or changing their original gift.
            const string exhaustedDay = "/api/years/2026/days/2";
            var budgetSnapshot = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var budgetRiddle = new RiddleDefinition("extra-retries", null, "Name a winter shape", ["snowflake"], 5);
            var budgetGift = new GiftDefinition("retry-gift", "extra-retries", "Fictional shop", "One gift", "Gift after the riddle", "retry-gift-" + aId);
            var budgetDefinition = new DayDefinition([budgetRiddle, budgetGift]);
            var budgetSaved = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(budgetSnapshot.GetProperty("revision").GetString(), [],
                [new DraftDayChange(aId, 2, budgetDefinition)], new() { [budgetGift.GiftRef] = new(aId, new DateOnly(2026, 12, 2), budgetGift.Id, "RETRY-FICTIONAL") })));
            var budgetPublished = await Json(await Post(admin, "/api/admin/season/publish", new { revision = budgetSaved.GetProperty("revision").GetString(), publishedRevision = budgetSnapshot.GetProperty("publishedRevision").GetString() }));
            Assert.Equal(HttpStatusCode.OK, (await Post(alice, exhaustedDay + "/open", new { })).StatusCode);
            for (var i = 0; i < 5; i++)
            {
                var wrong = await Json(await Post(alice, exhaustedDay + "/challenges/extra-retries/attempts", new { requestId = Guid.NewGuid(), textAnswer = "wrong answer" }));
                Assert.Equal(4 - i, wrong.GetProperty("attemptsRemaining").GetInt32());
            }
            Assert.Equal(HttpStatusCode.Conflict, (await Post(alice, exhaustedDay + "/challenges/extra-retries/attempts", new { requestId = Guid.NewGuid(), textAnswer = "snowflake" })).StatusCode);
            Assert.DoesNotContain("RETRY-FICTIONAL", await alice.GetStringAsync(exhaustedDay, ct));
            var more = new DayDefinition([budgetRiddle with { MaxAttempts = 8 }, budgetGift]);
            var moreSaved = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(budgetSaved.GetProperty("revision").GetString(), [], [new DraftDayChange(aId, 2, more)], new())));
            var morePublished = await Json(await Post(admin, "/api/admin/season/publish", new { revision = moreSaved.GetProperty("revision").GetString(), publishedRevision = budgetPublished.GetProperty("publishedRevision").GetString() }));
            var refreshed = await Json(await alice.GetAsync(exhaustedDay, ct));
            Assert.Equal(3, refreshed.GetProperty("blocks")[0].GetProperty("attemptsRemaining").GetInt32());
            Assert.DoesNotContain("RETRY-FICTIONAL", refreshed.GetRawText());
            var solved = await Json(await Post(alice, exhaustedDay + "/challenges/extra-retries/attempts", new { requestId = Guid.NewGuid(), textAnswer = "snowflake" }));
            Assert.Contains("RETRY-FICTIONAL", solved.GetRawText());
            Assert.Equal(2, solved.GetProperty("attemptsRemaining").GetInt32());
            var budgetProgress = (await blobs.Read<DayProgress>("state", $"progress/{aId}/2026/0/02.json", ct))!.Value;
            Assert.Equal(6, budgetProgress.Challenges["extra-retries"].Outcomes.Count);
            Assert.True(budgetProgress.Challenges["extra-retries"].Completed);
            // Decreasing the limit (or changing the accepted answer) is still forbidden.
            var lower = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(moreSaved.GetProperty("revision").GetString(), [], [new DraftDayChange(aId, 2, budgetDefinition)], new())));
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/admin/season/publish", new { revision = lower.GetProperty("revision").GetString(), publishedRevision = morePublished.GetProperty("publishedRevision").GetString() })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(lower.GetProperty("revision").GetString(), [], [new DraftDayChange(aId, 2, more)], new()))).StatusCode);

            // A protected email edit for one recipient must not prevent
            // publishing another recipient, or require clearing any progress.
            var scopeStart = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var scopePublication = (await content.Published(ct))!.Content;
            var aliceDoor = scopePublication.Season.Calendars.Single(c => c.RecipientId == aId).Days[new DateOnly(2026, 12, 3)];
            var invalidEmail = new DayDefinition(aliceDoor.Blocks.Select(b => b is EmailDefinition e ? e with { Subject = "Changed after send" } : b).ToArray());
            var bobUpdate = new DayDefinition([new MessageDefinition("note", null, "Bob independent publication")]);
            var scoped = await Json(await Patch(admin, "/api/admin/season/draft", new PatchDraftRequest(scopeStart.GetProperty("revision").GetString(), [],
                [new DraftDayChange(aId, 3, invalidEmail), new DraftDayChange(bId, 22, bobUpdate)], new())));
            var scopeRevision = scoped.GetProperty("revision").GetString();
            var scopePublishedRevision = scopeStart.GetProperty("publishedRevision").GetString();
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/admin/season/publish", new { revision = scopeRevision, publishedRevision = scopePublishedRevision })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/admin/season/publish", new { revision = scopeRevision, publishedRevision = scopePublishedRevision, recipientId = aId })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(alice, "/api/admin/season/publish", new { revision = scopeRevision, publishedRevision = scopePublishedRevision, recipientId = bId })).StatusCode);
            var scopeResult = await Json(await Post(coAdmin, "/api/admin/season/publish", new { revision = scopeRevision, publishedRevision = scopePublishedRevision, recipientId = bId }));
            var publishedScoped = (await content.Published(ct))!.Content;
            Assert.Equal("Fictional message", publishedScoped.Season.Calendars.Single(c => c.RecipientId == aId).Days[new DateOnly(2026, 12, 3)].Blocks.OfType<EmailDefinition>().Single().Subject);
            Assert.Equal("Bob independent publication", publishedScoped.Season.Calendars.Single(c => c.RecipientId == bId).Days[new DateOnly(2026, 12, 22)].Blocks.OfType<MessageDefinition>().Single().Text);
            Assert.Contains("Changed after send", scopeResult.GetProperty("content").GetRawText());
            Assert.Equal(scopeRevision, scopeResult.GetProperty("revision").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/season/discard-recipient", new { revision = scopeRevision, publishedRevision = scopePublishedRevision, recipientId = aId })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(alice, "/api/admin/season/discard-recipient", new { revision = scopeRevision, publishedRevision = scopeResult.GetProperty("publishedRevision").GetString(), recipientId = aId })).StatusCode);
            var discard = await Json(await Post(admin, "/api/admin/season/discard-recipient", new { revision = scopeRevision, publishedRevision = scopeResult.GetProperty("publishedRevision").GetString(), recipientId = aId }));
            Assert.DoesNotContain("Changed after send", discard.GetProperty("content").GetRawText());
            Assert.Contains("Bob independent publication", discard.GetProperty("content").GetRawText());
            Assert.Equal(scopeResult.GetProperty("publishedRevision").GetString(), discard.GetProperty("publishedRevision").GetString());
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, "/api/admin/season/publish", new { revision = discard.GetProperty("revision").GetString(), publishedRevision = discard.GetProperty("publishedRevision").GetString() })).StatusCode);

            var ownerSnapshot = await Json(await admin.GetAsync("/api/admin/season/draft", ct));
            var ownerRevision = ownerSnapshot.GetProperty("revision").GetString();
            var ownerPublicationRevision = ownerSnapshot.GetProperty("publishedRevision").GetString();
            var coPatch = new PatchDraftRequest(ownerRevision, [], [new DraftDayChange(bId, 23, new DayDefinition([new MessageDefinition("note", null, "Co-admin future surprise")]))], new());
            var coSaved = await Json(await Patch(coAdmin, "/api/admin/season/draft", coPatch));
            Assert.NotEqual(ownerRevision, coSaved.GetProperty("revision").GetString());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/season/publish", new { revision = ownerRevision, publishedRevision = ownerPublicationRevision })).StatusCode);
            Assert.Contains("Co-admin future surprise", (await admin.GetStringAsync("/api/admin/season/draft", ct)));
            // Remove access on every device without affecting the person's recipient role.
            clock.Now = clock.Now.AddMinutes(2);
            var coAdminPhone = factory.CreateClient();
            await RequestLink(coAdminPhone, "bob@example.test", "admin");
            Assert.Equal(HttpStatusCode.OK, (await Post(coAdminPhone, "/api/auth/exchange", new { token = Token(mailbox, "bob@example.test"), purpose = "admin" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await coAdmin.GetAsync("/api/admin/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(admin, $"/api/admin/administrators/{coAdminId}/access", new { active = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await coAdmin.GetAsync("/api/admin/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await coAdminPhone.GetAsync("/api/admin/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/admin/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Put(admin, $"/api/admin/administrators/{coAdminId}/access", new { active = true })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await coAdmin.GetAsync("/api/admin/me", ct)).StatusCode);
            await RequestLink(coAdminPhone, "bob@example.test", "admin");
            Assert.Equal(HttpStatusCode.OK, (await Post(coAdminPhone, "/api/auth/exchange", new { token = Token(mailbox, "bob@example.test"), purpose = "admin" })).StatusCode);

            // A new host using the same blobs resolves the original token and previously completed progress.
            await using var restarted = new Factory(mailbox, clock);
            var afterRestart = restarted.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
            afterRestart.DefaultRequestHeaders.Add("Cookie", aCookie);
            Assert.Equal(customWelcome.Heading, (await Json(await afterRestart.GetAsync("/api/welcome", ct))).GetProperty("heading").GetString());
            Assert.Equal(customWelcome.Hero!.Title, (await Json(await afterRestart.GetAsync("/api/me", ct))).GetProperty("calendarHero").GetProperty("title").GetString());
            Assert.Contains("ALICE-FICTIONAL", await afterRestart.GetStringAsync(day, ct));

            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/revoke", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await bob.GetAsync("/api/me", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Post(alice, "/api/auth/logout", new { purpose = "recipient" })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await afterRestart.GetAsync("/api/me", ct)).StatusCode);
            clock.Now = clock.Now.AddMinutes(2);
            await RequestLink(bob, "bob@example.test", "recipient");
            var expired = Token(mailbox, "bob@example.test");
            clock.Now = clock.Now.AddMinutes(16);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(bob, "/api/auth/exchange", new { token = expired, purpose = "recipient" })).StatusCode);
            clock.Now = clock.Now.AddHours(25);
            Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/admin/me", ct)).StatusCode);

            // Exercise the bounded per-recipient subscription storage without contacting a push provider.
            var pushAccount = new Account { Id = Guid.NewGuid().ToString("N"), Email = "push@example.test", DisplayName = "Push fixture", Role = PrivateAccounts.Recipient,
                Sessions = [new LoginSession("fixture-session", clock.Now.AddDays(1), PrivateAccounts.Recipient)] };
            var push = new CalendarPush(blobs, new PushSettings("fixture", "fixture", "mailto:fixture@example.test"),
                factory.Services.GetRequiredService<DeliveryCoordinator>(), clock);
            PushInput Device(int number) => new($"https://fcm.googleapis.com/fcm/send/fictional-{number}", new string('A', 87), new string('A', 22));
            for (int i = 0; i < 10; i++) await push.Subscribe(pushAccount, "fixture-session", Device(i), ct);
            var capError = await Assert.ThrowsAsync<CalendarRuleException>(() => push.Subscribe(pushAccount, "fixture-session", Device(10), ct));
            Assert.Equal(409, capError.StatusCode);
            await push.Unsubscribe(pushAccount, "fixture-session", Device(0).Endpoint, ct);
            await push.Subscribe(pushAccount, "fixture-session", Device(10), ct);
            Assert.Equal(10, (await blobs.Read<PushDevices>("state", $"subscriptions/{pushAccount.Id}/devices.json", ct))!.Value.Devices.Count);

            // The preview mailbox must continue working after its old 500-record listing limit.
            var mailboxSender = new PreviewMailboxSender(blobs, TimeProvider.System);
            for (int i = 0; i < 505; i++)
                await blobs.Write("state", $"preview-mail/fixture-{i:D3}.json", new PreviewMail("fixture@example.test", $"Fixture {i}", "Fictional", null, DateTimeOffset.UtcNow), ct: ct);
            Assert.Equal(300, (await mailboxSender.ReadRecent(ct)).Count);
            Assert.Equal(300, (await blobs.Keys("state", "preview-mail/", ct)).Count);
            var futureMailbox = new PreviewMailboxSender(blobs, new TestClock { Now = DateTimeOffset.UtcNow.AddDays(8) });
            Assert.Empty(await futureMailbox.ReadRecent(ct));
        }
        finally { Directory.Delete(mailbox, true); }
    }

    private static CalendarDefinition MakeCalendar(string id, string name, string? mediaId = null)
    {
        var days = Enumerable.Range(1, 24).ToDictionary(n => new DateOnly(2026, 12, n), n =>
            new DayDefinition([new MessageDefinition("note", null, name + "-only")]));
        days[new DateOnly(2026, 12, 3)] = new([
            new RiddleDefinition("puzzle", null, "What falls in winter?", ["snowflake"], 5),
            new GiftDefinition("gift", "puzzle", "Fictional shop", "A test", "Sample", "gift-" + id),
            new EmailDefinition("mail", "puzzle", "Fictional message", "Only test mail"),
            new MessageDefinition("after", "mail", name + "-after-email"),
            new VideoDefinition("video", "puzzle", "Fictional video", "https://example.test/clip.mp4", true),
            new RevealDefinition("video-reward", "video", name + "-after-video"),
            new PollDefinition("poll", null, "Favorite winter snack?", [new("tea", "Tea"), new("cocoa", "Cocoa")])]);
        if (mediaId is not null)
        {
            var day = days[new DateOnly(2026, 12, 3)];
            days[new DateOnly(2026, 12, 3)] = new([..day.Blocks,
                new ImageDefinition("photo", "puzzle", new(mediaId, "A fictional photo")),
                new GalleryDefinition("gallery", "puzzle", [new(mediaId, "First"), new(mediaId, "Second")])]);
        }
        return new(id, days);
    }

    private static async Task RequestLink(HttpClient client, string email, string purpose, string? returnPath = null)
        => Assert.Equal(HttpStatusCode.Accepted, (await Post(client, "/api/auth/request-link", new { email, purpose, returnPath })).StatusCode);

    private static string Token(string mailbox, string email)
    {
        var text = Directory.GetFiles(mailbox, "login-*.json").OrderByDescending(File.GetLastWriteTimeUtc)
            .Select(file => JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone())
            .First(record => record.GetProperty("email").GetString() == email).GetProperty("text").GetString()!;
        return text.Split("#token=")[1].Split('&')[0];
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object? body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = body is null ? new ByteArrayContent([]) : JsonContent.Create(body) };
        if (body is null) request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Add("X-Countdown-Request", "1");
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }
    private static Task<HttpResponseMessage> Patch(HttpClient client, string path, object body) => Write(client, HttpMethod.Patch, path, body);
    private static Task<HttpResponseMessage> Put(HttpClient client, string path, object body) => Write(client, HttpMethod.Put, path, body);
    private static Task<HttpResponseMessage> Write(HttpClient client, HttpMethod method, string path, object body)
    {
        var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Add("X-Countdown-Request", "1");
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }
    private static Task<HttpResponseMessage> Upload(HttpClient client, byte[] bytes)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/media") { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new("image/png");
        request.Headers.Add("Origin", "http://localhost");
        request.Headers.Add("X-Countdown-Request", "1");
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"Unexpected response status {(int)response.StatusCode}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }
}
