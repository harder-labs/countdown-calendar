using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DayDropCal.Core;

namespace DayDropCal.Api.Private;

public sealed record PrivateCalendarDay(int Year, int Day, string State, IReadOnlyList<VisibleBlock> Blocks, string Mode = "private");
public sealed record PrivateDayContext(Account Account, int Year, int Day, DayDefinition Definition, string ProgressKey, Dictionary<string, GiftAssignment> Gifts);
public sealed record PollResponse(string RecipientId, string DisplayName, int? ChoiceIndex);
public sealed record PollResults(int Day, string Prompt, string[] Choices, bool IsPractice, List<PollResponse> Responses);
public sealed record EmailDelivery(string State, string Claim, DateTimeOffset LeaseUntil, int Attempts);

public sealed class PrivateCalendars(BlobDocuments blobs, PrivateContent content, PrivateAccounts accounts, PrivateMedia media, PrivateOptions options, TimeProvider time, IEmailSender sender, DeliveryCoordinator deliveries)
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

    public async Task<object> AdminProgress(Account account, CancellationToken ct, bool summary = false)
    {
        var prefix = Prefix(account, options.Year);
        var keys = (await blobs.Keys("state", prefix, ct)).ToHashSet();
        var days = await Task.WhenAll(Enumerable.Range(1, 24).Select(async day =>
        {
            var key = ProgressKey(account, options.Year, day);
            var progress = keys.Contains(key) ? (await blobs.Read<DayProgress>("state", key, ct))?.Value : null;
            return new { day, opened = progress?.FirstOpenedAt is not null, completedChallenges = progress?.Challenges.Values.Count(c => c.Completed) ?? 0, sentEmails = progress?.SentEmailBlocks.Count ?? 0 };
        }));
        return summary ? new { account.Id, year = options.Year, openedDays = days.Count(d=>d.opened), completedChallenges = days.Sum(d=>d.completedChallenges), sentEmails = days.Sum(d=>d.sentEmails) }
            : (object)new { account.Id, year = options.Year, days };
    }

    public async Task<IReadOnlyList<PollResults>> AdminPollResults(bool includePractice, CancellationToken ct)
    {
        var publication = await Publication(options.Year, ct);
        if (publication is null) return [];

        // Match copied polls by their published question and ordered choice labels,
        // not block/choice IDs (which may differ between recipients). Repeated
        // identical polls on one door remain separate by their occurrence.
        var results = new Dictionary<(int Day, string Signature, int Occurrence, bool IsPractice), PollResults>();
        foreach (var calendar in publication.Season.Calendars)
        {
            var pollDays = calendar.Days.Where(d => d.Value.Blocks.Any(b => b is PollDefinition)).ToArray();
            if (pollDays.Length == 0) continue;
            var account = await accounts.FindRecipient(calendar.RecipientId, ct);
            if (account is null || account.IsTest && !includePractice) continue;

            var keys = (await blobs.Keys("state", Prefix(account, options.Year), ct)).ToHashSet();
            foreach (var (date, definition) in pollDays)
            {
                var key = ProgressKey(account, options.Year, date.Day);
                var progress = keys.Contains(key) ? (await blobs.Read<DayProgress>("state", key, ct))?.Value : null;
                var occurrences = new Dictionary<string, int>();
                foreach (var poll in definition.Blocks.OfType<PollDefinition>())
                {
                    var labels = poll.Choices.Select(c => c.Label).ToArray();
                    var signature = JsonSerializer.Serialize(new { poll.Prompt, labels });
                    var occurrence = occurrences.GetValueOrDefault(signature);
                    occurrences[signature] = occurrence + 1;
                    var groupKey = (date.Day, signature, occurrence, account.IsTest);
                    if (!results.TryGetValue(groupKey, out var group))
                        results[groupKey] = group = new(date.Day, poll.Prompt, labels, account.IsTest, []);

                    int? choiceIndex = null;
                    if (progress?.Challenges.TryGetValue(poll.Id, out var state) == true && state.Completed)
                    {
                        for (var i = 0; i < poll.Choices.Count; i++)
                            if (poll.Choices[i].Id == state.SelectedChoice) { choiceIndex = i; break; }
                    }
                    group.Responses.Add(new(account.Id, account.DisplayName, choiceIndex));
                }
            }
        }
        return results.Values.OrderBy(p => p.Day).ThenBy(p => p.IsPractice).ThenBy(p => p.Prompt, StringComparer.Ordinal).ToArray();
    }

    public async Task<PrivateDayContext?> Day(Account account, int year, int day, CancellationToken ct)
    {
        if (day is < 1 or > 24) return null;
        return DayFromPublication(account, year, day, await Publication(year, ct));
    }

    public static PrivateDayContext? DayFromPublication(Account account, int year, int day, SeasonPublication? publication)
    {
        if (day is < 1 or > 24 || publication?.Season.Year != year) return null;
        var calendar = publication.Season.Calendars.SingleOrDefault(c => c.RecipientId == account.Id);
        return calendar is null ? null : new(account, year, day, calendar.Days[new DateOnly(year, 12, day)], ProgressKey(account, year, day), publication.Gifts);
    }

    public async Task<PrivateCalendarDay> ReadDay(PrivateDayContext day, CancellationToken ct)
    {
        var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value ?? new();
        return await Project(day, progress, ct);
    }

    public async Task<PrivateCalendarDay> Open(Account account, int year, int dayNumber, CancellationToken ct)
    {
        // Resolve the current publication and record opening under the same
        // lock used by Publish. Email dispatch must not hold that lock.
        var day = await content.WithPublicationLock(async () =>
        {
            if (year != options.Year || dayNumber is < 1 or > 24)
                throw new CalendarRuleException("This door does not exist.", 404);
            if (!Available(account, year, dayNumber))
                throw new CalendarRuleException("This door is not available.", 423);
            var currentDay = await Day(account, year, dayNumber, ct)
                ?? throw new CalendarRuleException("This calendar does not exist.", 404);
            if (currentDay.Definition.Blocks.Count == 0)
                throw new CalendarRuleException("Your surprise is not quite ready. Please check back soon.", 423);
            await blobs.Change<DayProgress, bool>("state", currentDay.ProgressKey, current =>
            {
                if (current?.FirstOpenedAt is not null) return (null, true);
                current ??= new();
                current.FirstOpenedAt = time.GetUtcNow();
                return (current, true);
            }, ct);
            return currentDay;
        }, ct);
        if (day.Account.AutomaticEmail) await DispatchEligible(day, null, ct);
        return await ReadDay(day, ct);
    }

    public async Task<object> Attempt(PrivateDayContext day, string id, AttemptRequest request, CancellationToken ct)
    {
        var result = await blobs.Change<DayProgress, AttemptResult>("state", day.ProgressKey, current =>
        {
            if (current?.FirstOpenedAt is null) throw new CalendarRuleException("Open the door before answering.", 409);
            var attempt = DayRules.Attempt(day.Definition, current, id, request);
            return (current, attempt);
        }, ct);
        if (day.Account.AutomaticEmail) await DispatchEligible(day, null, ct);
        return new { result.Outcome, result.AttemptsRemaining, day = await ReadDay(day, ct) };
    }

    public async Task<PrivateCalendarDay> VideoStarted(PrivateDayContext day, string id, CancellationToken ct)
    {
        await blobs.Change<DayProgress, bool>("state", day.ProgressKey, current =>
        {
            if (current?.FirstOpenedAt is null) throw new CalendarRuleException("Open the door before playing a video.", 409);
            return (DayRules.MarkVideoStarted(day.Definition, current, id) ? current : null, true);
        }, ct);
        if (day.Account.AutomaticEmail) await DispatchEligible(day, null, ct);
        return await ReadDay(day, ct);
    }

    public async Task<PrivateCalendarDay> SendEmail(PrivateDayContext day, string id, CancellationToken ct)
    {
        var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value ?? new();
        if (progress.FirstOpenedAt is null || !day.Definition.Blocks.OfType<EmailDefinition>().Any(e => e.Id == id && DayRules.IsVisible(e, progress)))
            throw new CalendarRuleException("This surprise is not available.", 404);
        await DispatchEligible(day, id, ct);
        return await ReadDay(day, ct);
    }

    public async Task<object> SendGift(PrivateDayContext day, string id, CancellationToken ct)
    {
        var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value ?? new();
        var gift = day.Definition.Blocks.OfType<GiftDefinition>().SingleOrDefault(g => g.Id == id && DayRules.IsVisible(g, progress));
        var code = gift is null ? null : PrivateContent.BoundGift(day.Gifts, day.Account.Id, day.Year, day.Day, gift);
        if (progress.FirstOpenedAt is null || gift is null || code is null) throw new CalendarRuleException("This surprise is not available.", 404);
        var deliveryId = DeliveryCoordinator.Id("gift", day.ProgressKey + "/" + id);
        var state = await deliveries.Run(deliveryId, token => sender.Send(day.Account.Email, "Your DayDropCal gift",
            $"{gift.Brand} — {gift.Amount}\n\n{gift.Message}\n\nYour gift: {code}", deliveryId, token), ct);
        return new { state };
    }

    public async Task RetryOpenedEmails(Account account, SeasonPublication publication, CancellationToken ct)
    {
        // Most doors contain no emails. No progress/dispatch work is needed for them.
        var calendar = publication.Season.Calendars.FirstOrDefault(c=>c.RecipientId==account.Id);
        if (calendar is null || !calendar.Days.Values.Any(d=>d.Blocks.Any(b=>b is EmailDefinition))) return;
        var prefix = Prefix(account, options.Year);
        foreach (var key in await blobs.Keys("state", prefix, ct))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(key), out var day) || !Available(account, options.Year, day)) continue;
            var context = DayFromPublication(account, options.Year, day, publication);
            if (context is not null && context.Definition.Blocks.Any(b=>b is EmailDefinition))
                await DispatchEligible(context, null, ct, retryOnly: !account.AutomaticEmail);
        }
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

    private async Task DispatchEligible(PrivateDayContext day, string? explicitId, CancellationToken ct, bool retryOnly = false)
    {
        // Walk in content order, refreshing persisted gate state after each dispatch.
        foreach (var block in day.Definition.Blocks.OfType<EmailDefinition>())
        {
            if (explicitId is not null && block.Id != explicitId) continue;
            var progress = (await blobs.Read<DayProgress>("state", day.ProgressKey, ct))?.Value;
            if (progress is null || !DayRules.EligibleEmails(day.Definition, progress).Any(email => email.Id == block.Id)) continue;
            var deliveryId = DeliveryCoordinator.Id("content", day.ProgressKey + "/" + block.Id);
            if (retryOnly && await blobs.Read<EmailDelivery>("state", DeliveryCoordinator.Key(deliveryId), ct) is null) continue;
            var state = await deliveries.Run(deliveryId, token => sender.Send(day.Account.Email, block.Subject, block.Text, deliveryId, token, RichText.Render(block.Text, block.Format)), ct);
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
