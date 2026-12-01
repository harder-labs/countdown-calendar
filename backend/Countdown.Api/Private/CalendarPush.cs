using System.Net;
using System.Text.Json;
using WebPush;
using Countdown.Core;

namespace Countdown.Api.Private;

public sealed class PushExpiredException : Exception;
public sealed record PushSettings(string? PublicKey, string? PrivateKey, string? Subject)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey) && !string.IsNullOrWhiteSpace(Subject);
}
public sealed record PushInput(string? Endpoint, string? P256dh, string? Auth);
public sealed record SavedPush(string AccountId, string SessionHash, string Endpoint, string P256dh, string Auth, bool Active = true);
public sealed record PushDevices(List<SavedPush> Devices);
public sealed class CalendarPush(BlobDocuments blobs, PushSettings settings, DeliveryCoordinator delivery, TimeProvider time)
{
    private const int DeviceLimit = 10;
    private static string Key(string accountId) => "subscriptions/" + accountId + "/devices.json";
    private static string OwnerKey(string endpoint) => "subscription-owners/" + DeliveryCoordinator.Id("device", endpoint) + ".json";
    private sealed record PushOwner(string AccountId, string SessionHash);

    private bool ActiveSession(Account account, SavedPush subscription) =>
        subscription.Active && account.Sessions.Any(s => s.Hash == subscription.SessionHash && s.ExpiresAt > time.GetUtcNow());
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
            throw new CalendarRuleException("This browser's push subscription is not supported.");
        var subscription = new SavedPush(account.Id, session, input.Endpoint!, input.P256dh!, input.Auth!);
        await blobs.Change<PushDevices, bool>("state", Key(account.Id), current =>
        {
            var devices = (current?.Devices ?? []).Where(d => ActiveSession(account, d) && d.Endpoint != subscription.Endpoint).ToList();
            if (devices.Count >= DeviceLimit) throw new CalendarRuleException("Too many notification devices. Remove an existing device first.", 409);
            devices.Add(subscription);
            return (new PushDevices(devices), true);
        }, ct);
        // A browser endpoint belongs to its most recent account/session even when a device changes accounts.
        await blobs.Change<PushOwner, bool>("state", OwnerKey(subscription.Endpoint), _ => (new(account.Id, session), true), ct);
    }
    public async Task Unsubscribe(Account account, string session, string? endpoint, CancellationToken ct)
    {
        if (!ValidEndpoint(endpoint)) return;
        await blobs.Change<PushDevices, bool>("state", Key(account.Id), current =>
        {
            if (current is null || current.Devices.RemoveAll(d => d.Endpoint == endpoint && d.SessionHash == session) == 0) return (null, false);
            return (current, true);
        }, ct);
    }
    public async Task Send(Account account, string? session, string identity, string path, bool test, CancellationToken ct)
    {
        if (!settings.Enabled) return;
        var devices = (await blobs.Read<PushDevices>("state", Key(account.Id), ct))?.Value.Devices ?? [];
        foreach (var sub in devices)
        {
            if (!ActiveSession(account, sub) || sub.AccountId != account.Id || session is not null && sub.SessionHash != session || !ValidEndpoint(sub.Endpoint)) continue;
            var owner = (await blobs.Read<PushOwner>("state", OwnerKey(sub.Endpoint), ct))?.Value;
            if (owner?.AccountId != account.Id || owner.SessionHash != sub.SessionHash) continue;
            var id = DeliveryCoordinator.Id(test ? "push-test" : "push", identity + "/" + DeliveryCoordinator.Id("device", sub.Endpoint));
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
            if (result == "expired") await blobs.Change<PushDevices, bool>("state", Key(account.Id), current =>
            {
                if (current is null || current.Devices.RemoveAll(d => d == sub) == 0) return (null, false);
                return (current, true);
            }, ct);
        }
    }
}
