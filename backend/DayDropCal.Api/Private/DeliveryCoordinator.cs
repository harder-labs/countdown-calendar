using System.Security.Cryptography;
using System.Text;

namespace DayDropCal.Api.Private;

public sealed class DeliveryCoordinator(BlobDocuments blobs, TimeProvider time, ILogger<DeliveryCoordinator> logger)
{
    public static string Id(string kind, string identity) => kind + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    public static string Key(string id) => "deliveries/" + id + ".json";

    public async Task<string> Run(string id, Func<CancellationToken, Task> send, CancellationToken ct)
    {
        var key = Key(id);
        var claim = Guid.NewGuid().ToString("N");
        var state = await blobs.Change<EmailDelivery, string>("state", key, current =>
        {
            if (current?.State is "sent" or "expired") return (null, current.State);
            var now = time.GetUtcNow();
            if (current is not null && (current.LeaseUntil > now || current.Attempts >= 4)) return (null, current.Attempts >= 4 ? "failed" : "pending");
            return (new("pending", claim, now.AddMinutes(2), (current?.Attempts ?? 0) + 1), "claimed");
        }, ct);
        if (state != "claimed") return state;
        try
        {
            await send(ct);
            return await Finish("sent", ct);
        }
        catch (PushExpiredException) { return await Finish("expired", ct); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            logger.LogWarning("A calendar notification could not be submitted; it remains pending.");
            return "pending";
        }
        Task<string> Finish(string final, CancellationToken token) => blobs.Change<EmailDelivery,string>("state", key, current =>
            current?.Claim == claim ? (current with { State = final }, final) : (null, current?.State ?? "pending"), token);
    }
}
