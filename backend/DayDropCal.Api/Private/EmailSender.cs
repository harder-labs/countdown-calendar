using Azure.Storage.Blobs.Models;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace DayDropCal.Api.Private;

public interface IEmailSender
{
    Task Send(string email, string subject, string text, string idempotencyKey, CancellationToken ct, string? html = null);
}

public sealed class ResendEmailSender(HttpClient client, PrivateOptions options) : IEmailSender
{
    public async Task Send(string email, string subject, string text, string idempotencyKey, CancellationToken ct, string? html = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = html is null ? JsonContent.Create(new { from = options.EmailFrom, to = new[] { email }, subject, text })
                : JsonContent.Create(new { from = options.EmailFrom, to = new[] { email }, subject, text, html })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.EmailApiKey);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Email submission failed.");
    }
}

// Explicit loopback Development mode only. Never expose the mailbox via HTTP or use it in production.
public sealed class TestMailboxSender(PrivateOptions options) : IEmailSender
{
    public async Task Send(string email, string subject, string text, string idempotencyKey, CancellationToken ct, string? html = null)
    {
        Directory.CreateDirectory(options.TestMailbox!);
        var filename = Path.Combine(options.TestMailbox!, idempotencyKey + ".json");
        await File.WriteAllTextAsync(filename, JsonSerializer.Serialize(new { email, subject, text, html }), ct);
    }
}

public sealed record PreviewMail(string Email, string Subject, string Text, string? Html, DateTimeOffset SentAt);

// A separate HTTPS preview with fictional addresses, never a real sender or a production fallback.
public sealed class PreviewMailboxSender(BlobDocuments blobs, TimeProvider time) : IEmailSender
{
    private const int MessageLimit = 300;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    public async Task Send(string email, string subject, string text, string idempotencyKey, CancellationToken ct, string? html = null)
    {
        if (!email.EndsWith(".test", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Preview email must be fictional.");
        await blobs.Write("state", "preview-mail/" + idempotencyKey + ".json", new PreviewMail(email, subject, text, html, time.GetUtcNow()), ct: ct);
        await RetainRecent(ct);
    }

    public async Task<IReadOnlyList<PreviewMail>> ReadRecent(CancellationToken ct)
    {
        var keys = await RetainRecent(ct);
        var messages = await Task.WhenAll(keys.Select(async key => (await blobs.Read<PreviewMail>("state", key, ct))?.Value));
        return messages.OfType<PreviewMail>().OrderByDescending(message => message.SentAt).ToArray();
    }

    private async Task<IReadOnlyList<string>> RetainRecent(CancellationToken ct)
    {
        var container = blobs.Container("state");
        var items = new List<BlobItem>();
        await foreach (var item in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, "preview-mail/", ct))
            items.Add(item);
        var cutoff = time.GetUtcNow() - MaxAge;
        var retained = new List<string>();
        foreach (var item in items.OrderByDescending(item => item.Properties.LastModified))
        {
            if (retained.Count < MessageLimit && item.Properties.LastModified >= cutoff)
                retained.Add(item.Name);
            else
                await container.GetBlobClient(item.Name).DeleteIfExistsAsync(
                    conditions: new BlobRequestConditions { IfMatch = item.Properties.ETag }, cancellationToken: ct);
        }
        return retained;
    }
}
