using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countdown.Api.Private;
using Countdown.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Countdown.Tests;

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
            Assert.Equal(0, (await Json(await admin.GetAsync("/api/admin/recipients", ct))).GetArrayLength());

            var a = await Json(await Post(admin, "/api/admin/recipients", new { email = "alice@example.test", displayName = "Alice", timeZone = "America/Chicago", isTest = false }));
            var b = await Json(await Post(admin, "/api/admin/recipients", new { email = "bob@example.test", displayName = "Bob Test", timeZone = "Pacific/Kiritimati", isTest = true, testNow = "2026-12-01T00:00:00Z" }));
            var aId = a.GetProperty("id").GetString()!; var bId = b.GetProperty("id").GetString()!;
            Assert.Equal(2, (await Json(await admin.GetAsync("/api/admin/recipients", ct))).GetArrayLength());
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, "/api/admin/recipients", new { email = "alice@example.test", displayName = "Duplicate", timeZone = "UTC" })).StatusCode);
            var blobs = factory.Services.GetRequiredService<BlobDocuments>();
            var season = new Season(1, 2026, [MakeCalendar(aId, "Alice"), MakeCalendar(bId, "Bob")]);
            SeasonValidator.Validate(season);
            Assert.True(await blobs.Write("content", "2026/published.json", season, ct: ct));
            Assert.False(await blobs.Write("content", "2026/published.json", season, ct: ct));
            var gifts = new Dictionary<string, GiftAssignment>
            {
                ["gift-" + aId] = new(aId, new DateOnly(2026, 12, 3), "gift", "ALICE-FICTIONAL"),
                ["gift-" + bId] = new(bId, new DateOnly(2026, 12, 3), "gift", "BOB-FICTIONAL")
            };
            Assert.True(await blobs.Write("content", "2026/gifts.json", gifts, ct: ct));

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
            Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/api/admin/recipients", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Locked, (await bob.GetAsync("/api/years/2026/days/3", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await Post(admin, $"/api/admin/recipients/{aId}/test-clock", new { testNow = "2026-12-24T00:00:00Z" })).StatusCode);
            var ownA = await (await alice.GetAsync("/api/years/2026/days/1", ct)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            var ownB = await (await bob.GetAsync("/api/years/2026/days/1", ct)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("Alice-only", ownA); Assert.DoesNotContain("Bob-only", ownA);
            Assert.Contains("Bob-only", ownB); Assert.DoesNotContain("Alice-only", ownB);

            const string day = "/api/years/2026/days/3";
            var opened = await (await Post(alice, day + "/open", new { })).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain("ALICE-FICTIONAL", opened);
            Assert.DoesNotContain("acceptedAnswers", opened);
            var attempt = new { requestId = Guid.NewGuid(), textAnswer = "snowflkae!" };
            var concurrent = await Task.WhenAll(Post(alice, day + "/challenges/puzzle/attempts", attempt), Post(alice, day + "/challenges/puzzle/attempts", attempt));
            Assert.All(concurrent, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var reveal = await alice.GetStringAsync(day, ct);
            Assert.Contains("ALICE-FICTIONAL", reveal); Assert.DoesNotContain("BOB-FICTIONAL", reveal); Assert.Contains("Alice-after-email", reveal);
            Assert.Single(Directory.GetFiles(mailbox, "content-*.json"));
            var progress = (await blobs.Read<DayProgress>("state", $"progress/{aId}/2026/0/03.json", ct))!.Value;
            Assert.Single(progress.Challenges["puzzle"].Outcomes);
            Assert.Single(progress.SentEmailBlocks);
            var deliveryKey = Assert.Single(await blobs.Keys("state", "deliveries/content-", ct));
            var delivery = (await blobs.Read<EmailDelivery>("state", deliveryKey, ct))!.Value;
            Assert.Equal(1, delivery.Attempts);
            Assert.Equal("sent", delivery.State);

            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/test-clock", new { testNow = "2026-12-03T00:00:00Z" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(bob, "/api/preferences/email", new { automaticEmail = false })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post(bob, day + "/open", new { })).StatusCode);
            var bobAttempt = await (await Post(bob, day + "/challenges/puzzle/attempts", new { requestId = Guid.NewGuid(), textAnswer = "snowflake" })).Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain("Bob-after-email", bobAttempt);
            var manualEmail = await (await Post(bob, day + "/emails/mail/send", new { })).Content.ReadAsStringAsync(ct);
            Assert.Contains("Bob-after-email", manualEmail);
            Assert.DoesNotContain("ALICE-FICTIONAL", manualEmail);
            Assert.Equal(HttpStatusCode.OK, (await Post(admin, $"/api/admin/recipients/{bId}/reset", new { })).StatusCode);
            Assert.Equal("available", (await Json(await bob.GetAsync(day, ct))).GetProperty("state").GetString());
            Assert.Equal("opened", (await Json(await alice.GetAsync(day, ct))).GetProperty("state").GetString());

            // A new host using the same blobs resolves the original token and previously completed progress.
            await using var restarted = new Factory(mailbox, clock);
            var afterRestart = restarted.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
            afterRestart.DefaultRequestHeaders.Add("Cookie", aCookie);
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
        }
        finally { Directory.Delete(mailbox, true); }
    }

    private static CalendarDefinition MakeCalendar(string id, string name)
    {
        var days = Enumerable.Range(1, 24).ToDictionary(n => new DateOnly(2026, 12, n), n =>
            new DayDefinition([new MessageDefinition("note", null, name + "-only")]));
        days[new DateOnly(2026, 12, 3)] = new([
            new RiddleDefinition("puzzle", null, "What falls in winter?", ["snowflake"], 5),
            new GiftDefinition("gift", "puzzle", "Fictional shop", "A test", "Sample", "gift-" + id),
            new EmailDefinition("mail", "puzzle", "Fictional message", "Only test mail"),
            new MessageDefinition("after", "mail", name + "-after-email")]);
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

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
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
