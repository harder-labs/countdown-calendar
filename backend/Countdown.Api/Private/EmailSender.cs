using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Countdown.Api.Private;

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
    public async Task Send(string email, string subject, string text, string idempotencyKey, CancellationToken ct, string? html = null)
    {
        if (!email.EndsWith(".test", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Preview email must be fictional.");
        await blobs.Write("state", "preview-mail/" + idempotencyKey + ".json", new PreviewMail(email, subject, text, html, time.GetUtcNow()), ct: ct);
    }
}
