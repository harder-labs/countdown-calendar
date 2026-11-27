using System.Security.Cryptography;
using System.Text;
using Countdown.Core;

namespace Countdown.Api.Private;

public sealed record PrivateCalendarDay(int Year, int Day, string State, IReadOnlyList<VisibleBlock> Blocks, string Mode = "private");
public sealed record PrivateDayContext(Account Account, int Year, int Day, DayDefinition Definition, string ProgressKey, Dictionary<string, GiftAssignment> Gifts);
public sealed record EmailDelivery(string State, string Claim, DateTimeOffset LeaseUntil, int Attempts);

public sealed class PrivateCalendars(BlobDocuments blobs, PrivateContent content, PrivateMedia media, PrivateOptions options, TimeProvider time, IEmailSender sender, ILogger<PrivateCalendars> logger)
{
    public DateOnly LocalDate(Account account) => Availability.LocalDate(
        account.IsTest && account.TestNow is { } simulated ? simulated : time.GetUtcNow(),
        TimeZoneInfo.FindSystemTimeZoneById(account.TimeZone));
    public bool Available(Account account, int year, int day) => year == options.Year && Availability.IsAvailable(year, day, LocalDate(account), options.Cutoff);
    private static string Prefix(Account account, int year) => $"progress/{account.Id}/{year}/{account.ProgressVersion}/";
    private static string ProgressKey(Account account, int year, int day) => Prefix(account, year) + $"{day:D2}.json";

    private async Task<SeasonPublication?> Publication(int year, CancellationToken ct)
    {
        if (year != options.Year) return null;
        return (await content.Published(ct))?.Content;
    }

    public async Task<object?> Calendar(Account account, int year, CancellationToken ct)
    {
        if ((await Publication(year, ct))?.Season.Calendars.Any(c => c.RecipientId == account.Id) != true) return null;
        var localDate = LocalDate(account);
        var keys = (await blobs.Keys("state", Prefix(account, year), ct)).ToHashSet();
        return new { year, localDate, items = Enumerable.Range(1, 24).Select(day => new
        {
            day, state = !Availability.IsAvailable(year, day, localDate, options.Cutoff) ? "locked"
                : keys.Contains(ProgressKey(account, year, day)) ? "opened" : "available"
        }).ToArray() };
    }

    public async Task<object> AdminProgress(Account account, CancellationToken ct)
    {
        var prefix = Prefix(account, options.Year);
        var keys = (await blobs.Keys("state", prefix, ct)).ToHashSet();
        var days = await Task.WhenAll(Enumerable.Range(1, 24).Select(async day =>
        {
            var key = ProgressKey(account, options.Year, day);
            var progress = keys.Contains(key) ? (await blobs.Read<DayProgress>("state", key, ct))?.Value : null;
            return new { day, opened = progress?.FirstOpenedAt is not null, completedChallenges = progress?.Challenges.Values.Count(c => c.Completed) ?? 0, sentEmails = progress?.SentEmailBlocks.Count ?? 0 };
        }));
        return new { account.Id, year = options.Year, days };
    }

    public async Task<PrivateDayContext?> Day(Account account, int year, int day, CancellationToken ct)
    {
        if (day is < 1 or > 24) return null;
        var publication = await Publication(year, ct);
        var calendar = publication?.Season.Calendars.SingleOrDefault(c => c.RecipientId == account.Id);
        return calendar is null ? null : new(account, year, day, calendar.Days[new DateOnly(year, 12, day)], ProgressKey(account, year, day), publication!.Gifts);
    }

    public async Task<PrivateCalendarDay> ReadDay(PrivateDayContext day, CancellationToken ct)
    {
        var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value ?? new();
        return await Project(day, progress, ct);
    }

    public async Task<PrivateCalendarDay> Open(PrivateDayContext day, CancellationToken ct)
    {
        await blobs.Change<DayProgress, bool>("state", day.ProgressKey, current =>
        {
            if (current?.FirstOpenedAt is not null) return (null, true);
            current ??= new();
            current.FirstOpenedAt = time.GetUtcNow();
            return (current, true);
        }, ct);
        if (day.Account.AutomaticEmail) await DispatchEligible(day, null, ct);
        return await ReadDay(day, ct);
    }

    public async Task<object> Attempt(PrivateDayContext day, string id, AttemptRequest request, CancellationToken ct)
    {
        var result = await blobs.Change<DayProgress, AttemptResult>("state", day.ProgressKey, current =>
        {
            if (current?.FirstOpenedAt is null) throw new InvalidOperationException("Open the door before answering.");
            var attempt = DayRules.Attempt(day.Definition, current, id, request);
            return (current, attempt);
        }, ct);
        if (day.Account.AutomaticEmail) await DispatchEligible(day, null, ct);
        return new { result.Outcome, result.AttemptsRemaining, day = await ReadDay(day, ct) };
    }

    public async Task<PrivateCalendarDay> SendEmail(PrivateDayContext day, string id, CancellationToken ct)
    {
        var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value ?? new();
        if (progress.FirstOpenedAt is null || !day.Definition.Blocks.OfType<EmailDefinition>().Any(e => e.Id == id && DayRules.IsVisible(e, progress)))
            throw new KeyNotFoundException();
        await DispatchEligible(day, id, ct);
        return await ReadDay(day, ct);
    }

    private Task<PrivateCalendarDay> Project(PrivateDayContext day, DayProgress progress, CancellationToken ct)
    {
        return Task.FromResult(new PrivateCalendarDay(day.Year, day.Day, progress.FirstOpenedAt is null ? "available" : "opened",
            DayRules.Project(day.Definition, progress, gift => PrivateContent.BoundGift(day.Gifts, day.Account.Id, day.Year, day.Day, gift),
                (block, index, _) => $"/api/years/{day.Year}/days/{day.Day}/blocks/{block}/media/{index}")));
    }

    public async Task<StoredPhoto?> Photo(PrivateDayContext day, string blockId, int index, CancellationToken ct)
    {
        var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value ?? new();
        var block = day.Definition.Blocks.SingleOrDefault(b => b.Id == blockId && DayRules.IsVisible(b, progress));
        if (block is null || index < 0) return null;
        var photos = DayRules.GetPhotos(block);
        return index >= photos.Count ? null : await media.Read(photos[index].MediaId, ct);
    }

    private async Task DispatchEligible(PrivateDayContext day, string? explicitId, CancellationToken ct)
    {
        // Walk in content order, refreshing persisted gate state after each dispatch.
        foreach (var block in day.Definition.Blocks.OfType<EmailDefinition>())
        {
            if (explicitId is not null && block.Id != explicitId) continue;
            var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value;
            if (progress is null || !DayRules.EligibleEmails(day.Definition, progress).Any(email => email.Id == block.Id)) continue;
            var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(day.ProgressKey + "/" + block.Id)));
            var key = "deliveries/content-" + keyHash + ".json";
            var claim = Guid.NewGuid().ToString("N");
            var state = await blobs.Change<EmailDelivery, string>("state", key, current =>
            {
                if (current?.State == "sent") return (null, "sent");
                var now = time.GetUtcNow();
                if (current is not null && (current.LeaseUntil > now || current.Attempts >= 4)) return (null, "pending");
                return (new("pending", claim, now.AddMinutes(2), (current?.Attempts ?? 0) + 1), "claimed");
            }, ct);
            if (state == "claimed")
            {
                try
                {
                    await sender.Send(day.Account.Email, block.Subject, block.Text, "content-" + keyHash, ct, RichText.Render(block.Text, block.Format));
                    state = await blobs.Change<EmailDelivery, string>("state", key, current =>
                        current?.Claim == claim ? (current with { State = "sent" }, "sent") : (null, current?.State ?? "pending"), ct);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
                {
                    logger.LogWarning("A calendar email could not be submitted; it remains pending.");
                    continue;
                }
            }
            if (state == "sent")
            {
                await blobs.Change<DayProgress, bool>("state", day.ProgressKey, current =>
                {
                    if (current is null || current.SentEmailBlocks.Contains(block.Id)) return (null, false);
                    DayRules.MarkEmailSent(day.Definition, current, block.Id);
                    return (current, true);
                }, ct);
            }
        }
    }
}
