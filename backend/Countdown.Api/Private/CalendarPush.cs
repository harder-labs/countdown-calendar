using System.Net;
using System.Text.Json;
using WebPush;

namespace Countdown.Api.Private;

public sealed class PushExpiredException : Exception;
public sealed record PushSettings(string? PublicKey, string? PrivateKey, string? Subject)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey) && !string.IsNullOrWhiteSpace(Subject);
}
public sealed record PushInput(string? Endpoint, string? P256dh, string? Auth);
public sealed record SavedPush(string AccountId, string SessionHash, string Endpoint, string P256dh, string Auth, bool Active = true);
public sealed class CalendarPush(BlobDocuments blobs, PushSettings settings, DeliveryCoordinator delivery, TimeProvider time)
{
    private static string Key(string endpoint) => "subscriptions/" + DeliveryCoordinator.Id("device", endpoint) + ".json";
    public static bool ValidEndpoint(string? endpoint)
    {
        if (endpoint is null || endpoint.Length > 2048 || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
        return uri.Host is "fcm.googleapis.com" or "updates.push.services.mozilla.com" or "web.push.apple.com"
            || uri.Host.EndsWith(".push.apple.com", StringComparison.Ordinal);
    }
    private static bool ValidKey(string? value, int length) => value is not null && value.Length == length && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    public async Task Subscribe(Account account, string session, PushInput input, CancellationToken ct)
    {
        if (!settings.Enabled || !ValidEndpoint(input.Endpoint) || !ValidKey(input.P256dh, 87) || !ValidKey(input.Auth, 22))
            throw new ArgumentException("This browser's push subscription is not supported.");
        await blobs.Change<SavedPush,bool>("state", Key(input.Endpoint!), _ => (new(account.Id, session, input.Endpoint!, input.P256dh!, input.Auth!), true), ct);
    }
    public async Task Unsubscribe(Account account, string session, string? endpoint, CancellationToken ct)
    {
        if (!ValidEndpoint(endpoint)) return;
        await blobs.Change<SavedPush,bool>("state", Key(endpoint!), current => current is not null && current.AccountId == account.Id && current.SessionHash == session ? (current with { Active = false }, true) : (null, false), ct);
    }
    public async Task Send(Account account, string? session, string identity, string path, bool test, CancellationToken ct)
    {
        if (!settings.Enabled) return;
        foreach (var key in await blobs.Keys("state", "subscriptions/", ct))
        {
            var sub = (await blobs.Read<SavedPush>("state", key, ct))?.Value;
            if (sub is not { Active: true } || sub.AccountId != account.Id || session is not null && sub.SessionHash != session
                || !account.Sessions.Any(s => s.Hash == sub.SessionHash && s.ExpiresAt > time.GetUtcNow()) || !ValidEndpoint(sub.Endpoint)) continue;
            var id = DeliveryCoordinator.Id(test ? "push-test" : "push", identity + "/" + key);
            var result = await delivery.Run(id, async token =>
            {
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
                using var client = new WebPushClient(http);
                try
                {
                    await client.SendNotificationAsync(new PushSubscription(sub.Endpoint, sub.P256dh, sub.Auth),
                        JsonSerializer.Serialize(new { title = "Countdown Calendar", body = test ? "Your test reminder is here!" : "A new door is waiting for you.", url = path, tag = id }),
                        new VapidDetails(settings.Subject!, settings.PublicKey!, settings.PrivateKey!), token);
                }
                catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound) { throw new PushExpiredException(); }
                catch (WebPushException) { throw new HttpRequestException("Push provider rejected submission."); }
            }, ct);
            if (result == "expired") await blobs.Change<SavedPush,bool>("state", key, current => current == sub ? (sub with { Active = false }, true) : (null, false), ct);
        }
    }
}
