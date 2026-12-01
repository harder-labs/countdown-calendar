using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DayDropCal.Tests;

public sealed class DemoRateLimitTests
{
    [Fact]
    public async Task PublicAliasesRedirectOnlySafePageRequestsToCanonicalHost()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Calendar:Mode"] = "Demo",
                ["Calendar:PublicOrigin"] = "https://example.test",
                ["Calendar:RedirectHosts"] = "www.example.test,old.example.test"
            };
            foreach (var setting in settings) builder.UseSetting(setting.Key, setting.Value);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://www.example.test") });
        var ct = TestContext.Current.CancellationToken;
        var redirect = await client.GetAsync("/demo?source=www", ct);
        Assert.Equal(HttpStatusCode.PermanentRedirect, redirect.StatusCode);
        Assert.Equal("https://example.test/demo?source=www", redirect.Headers.Location?.AbsoluteUri);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/demo", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("https://unrelated.example.test/", ct)).StatusCode);
    }

    [Fact]
    public async Task SetupModeServesOnlyPlaceholderAndHealth()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            var settings = new Dictionary<string, string?> { ["Calendar:Mode"] = "Setup" };
            foreach (var setting in settings) builder.UseSetting(setting.Key, setting.Value);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
        });
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var root = await client.GetAsync("/", ct);
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        Assert.Contains("This private calendar is being set up", await root.Content.ReadAsStringAsync(ct));
        Assert.Equal("noindex, nofollow", root.Headers.GetValues("X-Robots-Tag").Single());
        foreach (var path in new[] { "/api/me", "/demo", "/admin", "/years/2026/days/1", "/index.html" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz", ct)).StatusCode);
    }

    [Fact]
    public async Task DemoRateLimitReturnsHelpfulResponseWithoutBlockingHealth()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Calendar:Mode"] = "Demo",
                ["Calendar:DemoRequestsPerMinute"] = "3"
            };
            foreach (var setting in settings) builder.UseSetting(setting.Key, setting.Value);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
        });
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me", ct)).StatusCode);
        var rejected = await client.GetAsync("/api/me", ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        Assert.Equal("no-store", rejected.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz", ct)).StatusCode);
    }
}
