using Azure.Identity;
using Azure.Storage.Blobs;
using DayDropCal.Api.Private;
using DayDropCal.Core;
using Xunit;

namespace DayDropCal.Tests;

public sealed class AzureBlobSmokeTests
{
    public static bool HasAzureScratch => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COUNTDOWN_AZURE_BLOB_TEST_URI"));
    private sealed record Counter(int Value);

    // Optional live smoke test. The operator must provide a dedicated disposable storage account.
    [Fact(Skip = "No disposable Azure storage account was configured.", SkipUnless = nameof(HasAzureScratch))]
    public async Task ConditionalBlobWritesWorkAgainstAzure()
    {
        var ct = TestContext.Current.CancellationToken;
        var uri = new Uri(Environment.GetEnvironmentVariable("COUNTDOWN_AZURE_BLOB_TEST_URI")!);
        Assert.Equal("https", uri.Scheme);
        var service = new BlobServiceClient(uri, new AzureCliCredential());
        var name = "countdown-smoke-" + Guid.NewGuid().ToString("N");
        var container = service.GetBlobContainerClient(name);
        await container.CreateAsync(cancellationToken: ct);
        try
        {
            var blobs = new BlobDocuments(service);
            Assert.True(await blobs.Write(name, "counter.json", new Counter(0), ct: ct));
            Assert.False(await blobs.Write(name, "counter.json", new Counter(999), ct: ct));
            var version = (await blobs.Read<Counter>(name, "counter.json", ct))!;
            Assert.True(await blobs.Write(name, "counter.json", new Counter(1), version.ETag, ct));
            Assert.False(await blobs.Write(name, "counter.json", new Counter(999), version.ETag, ct));
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => blobs.Change<Counter, int>(name, "counter.json", current =>
            {
                var next = current!.Value + 1;
                return (new Counter(next), next);
            }, ct)));
            Assert.Equal(5, (await blobs.Read<Counter>(name, "counter.json", ct))!.Value.Value);

            var progress = new DayProgress { FirstOpenedAt = DateTimeOffset.UtcNow };
            progress.SentEmailBlocks.Add("sample-email");
            Assert.True(await blobs.Write(name, "progress/01.json", progress, ct: ct));
            Assert.Contains("sample-email", (await blobs.Read<DayProgress>(name, "progress/01.json", ct))!.Value.SentEmailBlocks);
            Assert.Single(await blobs.Keys(name, "progress/", ct));
        }
        finally { await container.DeleteIfExistsAsync(cancellationToken: ct); }
    }
}
