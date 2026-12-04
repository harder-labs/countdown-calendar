using System.Text.Json;
using Azure;
using DayDropCal.Core;

namespace DayDropCal.Api.Private;

public sealed record PublishedSnapshot(SeasonPublication Content, string Revision, ETag ETag);
public sealed record DraftSnapshot(SeasonPublication Content, string? Revision, string? PublishedRevision, IReadOnlyDictionary<string, int[]> FrozenDays);
public sealed record SaveDraftRequest(SeasonPublication Content, string? Revision);
public sealed record DraftVersions(string? Revision, string? PublishedRevision);
public sealed record DraftMetadata(string? Revision, string? PublishedRevision, IReadOnlyDictionary<string, int[]> FrozenDays);
public sealed record DraftDayChange(string RecipientId, int Day, DayDefinition Definition);
public sealed record PatchDraftRequest(string? Revision, IReadOnlyList<string> AddedRecipients, IReadOnlyList<DraftDayChange> Days, Dictionary<string, GiftAssignment?> Gifts);
public sealed record PublishDraftRequest(string? Revision, string? PublishedRevision, string? RecipientId = null);
public sealed record DiscardRecipientDraftRequest(string? Revision, string? PublishedRevision, string RecipientId);
public sealed record CalendarHero(string Tagline, string Title, string Accent, string Description)
{
    public static CalendarHero Default { get; } = new("A little joy behind every door", "The December", "Countdown", "Twenty-four days of small surprises, warm wishes, and a little winter magic.");
}

public sealed record WelcomePage(string Heading, string Message, CalendarHero? Hero = null)
{
    public static WelcomePage Default { get; } = new("A little magic to get started", "Enter your email address to receive a one-time sign-in link. No password needed.", CalendarHero.Default);
}

public sealed record WelcomeSettings(string Heading, string Message, CalendarHero? Hero, string? Revision);

public sealed record PreviewRequest(string RecipientId, int Day, string[]? Completed, string[]? SentEmails, DayDefinition? Definition = null, string[]? StartedVideos = null);

public sealed class PrivateContent(BlobDocuments blobs, PrivateAccounts accounts, PrivateMedia media, PrivateOptions options, TimeProvider time)
{
    private readonly string publicationKey = $"{options.Year}/publication.json";
    private readonly string draftKey = $"{options.Year}/draft.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private BlobDocument<SeasonPublication>? publicationCache;
    private const string welcomeKey = "welcome.json";
    private readonly SemaphoreSlim welcomeLock = new(1);
    // Serialize saves and publishes within the single private app replica.
    // Conditional Blob writes remain the authority across app revisions.
    private readonly SemaphoreSlim editLock = new(1);
    private WelcomePage? welcomeCache;
    private DateTimeOffset welcomeCheckedAt;

    // This separate document contains presentation text only. Public endpoints
    // project just the sign-in greeting; the calendar hero is recipient-only.
    // A small cache avoids a storage read for every unauthenticated page visit.
    public async Task<WelcomePage> Welcome(CancellationToken ct)
    {
        await welcomeLock.WaitAsync(ct);
        try
        {
            if (welcomeCache is not null && time.GetUtcNow() - welcomeCheckedAt < TimeSpan.FromSeconds(30))
                return welcomeCache;
            var document = await blobs.Read<WelcomePage>("content", welcomeKey, ct);
            var saved = document?.Value ?? WelcomePage.Default;
            welcomeCache = saved with { Hero = saved.Hero ?? CalendarHero.Default };
            welcomeCheckedAt = time.GetUtcNow();
            return welcomeCache;
        }
        finally { welcomeLock.Release(); }
    }

    public async Task<WelcomeSettings> AdminWelcome(CancellationToken ct)
    {
        await welcomeLock.WaitAsync(ct);
        try
        {
            var document = await blobs.Read<WelcomePage>("content", welcomeKey, ct);
            var saved = document?.Value ?? WelcomePage.Default;
            welcomeCache = saved with { Hero = saved.Hero ?? CalendarHero.Default };
            var welcomeRevision = document?.ETag.ToString();
            welcomeCheckedAt = time.GetUtcNow();
            return new(welcomeCache.Heading, welcomeCache.Message, welcomeCache.Hero, welcomeRevision);
        }
        finally { welcomeLock.Release(); }
    }

    public async Task<WelcomeSettings> SaveWelcome(WelcomeSettings input, CancellationToken ct)
    {
        if (input.Heading is not { Length: > 0 and <= 120 } || string.IsNullOrWhiteSpace(input.Heading)
            || input.Heading.Any(char.IsControl) || input.Message is not { Length: > 0 and <= 2000 } || string.IsNullOrWhiteSpace(input.Message))
            throw new CalendarRuleException("Enter a heading (up to 120 characters) and welcome message (up to 2000 characters).");
        var hero = input.Hero ?? CalendarHero.Default;
        if (hero.Tagline is not { Length: <= 120 } || hero.Title is not { Length: > 0 and <= 120 } || string.IsNullOrWhiteSpace(hero.Title)
            || hero.Accent is not { Length: <= 120 } || hero.Description is not { Length: <= 1000 })
            throw new CalendarRuleException("Enter a calendar title and keep the other calendar text within its length limits.");
        var value = new WelcomePage(input.Heading.Trim(), input.Message.Trim(),
            new CalendarHero(hero.Tagline.Trim(), hero.Title.Trim(), hero.Accent.Trim(), hero.Description.Trim()));
        await welcomeLock.WaitAsync(ct);
        try
        {
            var current = await blobs.Read<WelcomePage>("content", welcomeKey, ct);
            string? welcomeRevision;
            if (current?.Value != value)
            {
                if (current?.ETag.ToString() != input.Revision)
                    throw new CalendarRuleException("Another administrator saved the welcome page. Your edits have not been overwritten.", 409);
                var revision = await blobs.WriteVersion("content", welcomeKey, value, current?.ETag, ct) ?? throw new StorageConflictException();
                welcomeRevision = revision.ToString();
            }
            else welcomeRevision = current!.ETag.ToString();
            welcomeCache = value;
            welcomeCheckedAt = time.GetUtcNow();
            return new(value.Heading, value.Message, value.Hero, welcomeRevision);
        }
        finally { welcomeLock.Release(); }
    }

    public async Task<PublishedSnapshot?> Published(CancellationToken ct)
    {
        // Blob ETag validation prevents serving stale content across app revisions.
        // Unchanged publications are neither downloaded nor revalidated/deserialized.
        var cached = publicationCache;
        var current = await blobs.Read("content", publicationKey, ct, cached);
        if (current is null) { publicationCache = null; return null; }
        if (!ReferenceEquals(current, cached))
        {
            SeasonValidator.Validate(current.Value.Season, allowEmptyDays: true);
            if (current.Value.Season.Year != options.Year || current.Value.Gifts is null)
                throw new InvalidDataException("Invalid published season.");
            publicationCache = current;
        }
        return new(current.Value, current.ETag.ToString(), current.ETag);
    }

    // Opening and publishing share this short local critical section, so a
    // recipient opens either the old published door or the new one, never a
    // stale definition while the publisher checks saved interactions.
    public async Task<T> WithPublicationLock<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await editLock.WaitAsync(ct);
        try { return await action(); }
        finally { editLock.Release(); }
    }

    public async Task<DraftVersions> Versions(CancellationToken ct)
    {
        var draft = blobs.Version("content", draftKey, ct);
        var published = blobs.Version("content", publicationKey, ct);
        return new(await draft, await published);
    }

    public async Task<DraftSnapshot> Draft(CancellationToken ct)
    {
        var published = await Published(ct);
        var draft = await blobs.Read<SeasonPublication>("content", draftKey, ct);
        var content = draft?.Value ?? published?.Content ?? new(new Season(1, options.Year, []), new());
        return new(content, draft?.ETag.ToString(), published?.Revision, EditableDays(published));
    }

    public async Task<DraftSnapshot> Save(SaveDraftRequest request, CancellationToken ct)
    {
        await editLock.WaitAsync(ct);
        try { return await SaveCore(request, ct); }
        finally { editLock.Release(); }
    }

    private async Task<DraftSnapshot> SaveCore(SaveDraftRequest request, CancellationToken ct)
    {
        await ValidateDraft(request.Content, ct);
        var existing = await blobs.Read<SeasonPublication>("content", draftKey, ct);
        if (existing?.ETag.ToString() != request.Revision)
        {
            // An interrupted response can leave the exact submitted draft already saved.
            // An identical retry is safe; different content must never overwrite a newer draft.
            if (existing is not null && JsonSerializer.Serialize(existing.Value, Json) == JsonSerializer.Serialize(request.Content, Json))
                return await Draft(ct);
            throw new StorageConflictException();
        }
        var revision = await blobs.WriteVersion("content", draftKey, request.Content, existing?.ETag, ct) ?? throw new StorageConflictException();
        var published = await Published(ct);
        return new(request.Content, revision.ToString(), published?.Revision, EditableDays(published));
    }

    // Keep Blob storage and the full draft format unchanged; only send edited
    // doors/assignments over the browser connection for ordinary saves.
    public async Task<DraftMetadata> Patch(PatchDraftRequest request, CancellationToken ct)
    {
        await editLock.WaitAsync(ct);
        try { return await PatchCore(request, ct); }
        finally { editLock.Release(); }
    }

    private async Task<DraftMetadata> PatchCore(PatchDraftRequest request, CancellationToken ct)
    {
        var existing = await blobs.Read<SeasonPublication>("content", draftKey, ct);
        if (existing?.ETag.ToString() != request.Revision) throw new StorageConflictException();
        if (request.AddedRecipients is null || request.Days is null || request.Gifts is null
            || request.AddedRecipients.Count > 100 || request.Days.Count > 2400 || request.Gifts.Count > 10000)
            throw new CalendarRuleException("Invalid draft changes.");
        var published = await Published(ct);
        var current = existing?.Value ?? published?.Content ?? new(new Season(1, options.Year, []), new());
        var calendars = current.Season.Calendars.ToDictionary(c => c.RecipientId, StringComparer.Ordinal);
        foreach (var recipient in request.AddedRecipients)
        {
            if (!PrivateAccounts.ValidId(recipient) || calendars.ContainsKey(recipient))
                throw new CalendarRuleException("Invalid or duplicate new calendar.");
            calendars.Add(recipient, new(recipient, Enumerable.Range(1, 24).ToDictionary(n => new DateOnly(options.Year, 12, n), _ => new DayDefinition([]))));
        }
        var seen = new HashSet<(string, int)>();
        foreach (var change in request.Days)
        {
            if (change is null || !PrivateAccounts.ValidId(change.RecipientId) || change.Day is < 1 or > 24 || change.Definition is null
                || !seen.Add((change.RecipientId, change.Day)) || !calendars.TryGetValue(change.RecipientId, out var calendar))
                throw new CalendarRuleException("Invalid or duplicate edited door.");
            var days = calendar.Days.ToDictionary();
            days[new DateOnly(options.Year, 12, change.Day)] = change.Definition;
            calendars[change.RecipientId] = calendar with { Days = days };
        }
        var gifts = new Dictionary<string, GiftAssignment>(current.Gifts);
        foreach (var (key, value) in request.Gifts)
            if (value is null) gifts.Remove(key); else gifts[key] = value;
        var edited = new SeasonPublication(current.Season with { Calendars = calendars.Values.ToArray() }, gifts);
        await ValidateDraft(edited, ct);
        var revision = await blobs.WriteVersion("content", draftKey, edited, existing?.ETag, ct) ?? throw new StorageConflictException();
        // Return only metadata tied to the exact write, never a later writer's revision.
        published = await Published(ct);
        return new(revision.ToString(), published?.Revision, EditableDays(published));
    }

    public async Task<DraftSnapshot> Publish(PublishDraftRequest request, CancellationToken ct)
    {
        await editLock.WaitAsync(ct);
        try { return await PublishCore(request, ct); }
        finally { editLock.Release(); }
    }

    private async Task<DraftSnapshot> PublishCore(PublishDraftRequest request, CancellationToken ct)
    {
        var draft = await blobs.Read<SeasonPublication>("content", draftKey, ct);
        if (draft is null || draft.ETag.ToString() != request.Revision) throw new StorageConflictException();
        var previous = await Published(ct);
        if (previous?.Revision != request.PublishedRevision) throw new StorageConflictException();
        var publication = draft.Value;
        if (request.RecipientId is { } recipientId)
        {
            if (!PrivateAccounts.ValidId(recipientId) || !draft.Value.Season.Calendars.Any(c => c.RecipientId == recipientId))
                throw new CalendarRuleException("Select a calendar to publish.");
            var current = previous?.Content ?? new SeasonPublication(new Season(1, options.Year, []), new());
            publication = ReplaceRecipient(current, draft.Value, recipientId);
        }
        await ValidatePublication(publication, ct);
        if (previous is not null) await ProtectProgress(previous.Content, publication, ct);
        // A newer draft save may occur while validating; don't publish an older saved revision.
        var latest = await blobs.Read<SeasonPublication>("content", draftKey, ct);
        if (latest?.ETag != draft.ETag) throw new StorageConflictException();
        var revision = await blobs.WriteVersion("content", publicationKey, publication, previous?.ETag, ct) ?? throw new StorageConflictException();
        var published = new PublishedSnapshot(publication, revision.ToString(), revision);
        publicationCache = new(publication, revision);
        return new(draft.Value, draft.ETag.ToString(), published.Revision, EditableDays(published));
    }

    // Copy only the chosen recipient's calendar and gifts. Other recipients'
    // draft or published content is never affected by a scoped operation.
    private static SeasonPublication ReplaceRecipient(SeasonPublication destination, SeasonPublication source, string recipientId)
    {
        var calendars = destination.Season.Calendars.Where(c => c.RecipientId != recipientId).ToList();
        if (source.Season.Calendars.SingleOrDefault(c => c.RecipientId == recipientId) is { } replacement)
        {
            var index = destination.Season.Calendars.ToList().FindIndex(c => c.RecipientId == recipientId);
            calendars.Insert(index < 0 ? calendars.Count : index, replacement);
        }
        var gifts = destination.Gifts.Where(g => g.Value?.RecipientId != recipientId).ToDictionary(g => g.Key, g => g.Value);
        foreach (var (key, gift) in source.Gifts.Where(g => g.Value?.RecipientId == recipientId))
            if (!gifts.TryAdd(key, gift)) throw new CalendarRuleException("A gift reference is already used by another recipient.");
        return new(destination.Season with { Calendars = calendars }, gifts);
    }

    public async Task<DraftSnapshot> DiscardRecipientDraft(DiscardRecipientDraftRequest request, CancellationToken ct)
    {
        if (!PrivateAccounts.ValidId(request.RecipientId)) throw new CalendarRuleException("Select a recipient.");
        await editLock.WaitAsync(ct);
        try
        {
            var draft = await blobs.Read<SeasonPublication>("content", draftKey, ct);
            var previous = await Published(ct);
            if (draft?.ETag.ToString() != request.Revision || previous?.Revision != request.PublishedRevision)
                throw new StorageConflictException();
            if (draft is null) return await Draft(ct);
            var published = previous?.Content ?? new SeasonPublication(new Season(1, options.Year, []), new());
            return await SaveCore(new(ReplaceRecipient(draft.Value, published, request.RecipientId), request.Revision), ct);
        }
        finally { editLock.Release(); }
    }

    public async Task<PrivateCalendarDay?> Preview(PreviewRequest input, CancellationToken ct)
    {
        if (input.Day is < 1 or > 24) return null;
        // Preview exactly the in-memory door the administrator is editing. No draft
        // save, publication read, progress scan, or external email is needed.
        var day = input.Definition;
        if (day is null)
        {
            var draft = (await blobs.Read<SeasonPublication>("content", draftKey, ct))?.Value
                ?? (await Published(ct))?.Content;
            var calendar = draft?.Season.Calendars.SingleOrDefault(c => c.RecipientId == input.RecipientId);
            if (calendar is null || !calendar.Days.TryGetValue(new DateOnly(options.Year, 12, input.Day), out day)) return null;
        }
        try { SeasonValidator.ValidateDay(day); }
        catch (InvalidDataException ex) { throw new CalendarRuleException(ex.Message); }
        var progress = new DayProgress { FirstOpenedAt = time.GetUtcNow() };
        foreach (var block in day.Blocks)
        {
            if (!DayRules.IsVisible(block, progress)) continue;
            if ((input.Completed ?? []).Contains(block.Id) && block is ChallengeDefinition or PollDefinition)
                progress.Challenges[block.Id] = new() { Completed = true };
            if ((input.StartedVideos ?? []).Contains(block.Id) && block is VideoDefinition)
                DayRules.MarkVideoStarted(day, progress, block.Id);
            if ((input.SentEmails ?? []).Contains(block.Id) && block is EmailDefinition)
                DayRules.MarkEmailSent(day, progress, block.Id);
        }
        return new(options.Year, input.Day, "opened", DayRules.Project(day, progress,
            _ => null,
            (_, _, photo) => "/api/admin/media/" + photo.MediaId));
    }

    public static string? BoundGift(Dictionary<string, GiftAssignment> gifts, string recipient, int year, int day, GiftDefinition definition) =>
        gifts.TryGetValue(definition.GiftRef, out var gift) && gift is not null && gift.RecipientId == recipient
        && gift.Date == new DateOnly(year, 12, day) && gift.BlockId == definition.Id ? gift.Code : null;

    private async Task ValidateDraft(SeasonPublication content, CancellationToken ct)
    {
        if (content is null || content.Season is null || content.Gifts is null || content.Season.Year != options.Year
            || content.Season.SchemaVersion != 1 || content.Season.Calendars is null || content.Season.Calendars.Count > 100
            || content.Gifts.Count > 10000) throw new CalendarRuleException("Invalid draft season.");
        var known = (await accounts.List(ct)).Where(a => a.Role == PrivateAccounts.Recipient).Select(a => a.Id).ToHashSet();
        var seen = new HashSet<string>();
        foreach (var calendar in content.Season.Calendars)
        {
            if (calendar is null || !known.Contains(calendar.RecipientId) || !seen.Add(calendar.RecipientId) || calendar.Days is null || calendar.Days.Count != 24)
                throw new CalendarRuleException("Draft calendars must belong to distinct known recipients and contain 24 days.");
            for (var day = 1; day <= 24; day++)
            {
                if (!calendar.Days.TryGetValue(new DateOnly(options.Year, 12, day), out var definition)
                    || definition?.Blocks is null || definition.Blocks.Count > 40 || definition.Blocks.Any(b => b is null))
                    throw new CalendarRuleException("Invalid draft day or block count.");
                var ids = new HashSet<string>();
                foreach (var block in definition.Blocks)
                {
                    if (string.IsNullOrWhiteSpace(block.Id) || block.Id.Length > 64 || !block.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || !ids.Add(block.Id))
                        throw new CalendarRuleException("Each draft block needs a unique valid ID.");
                    var fieldsPresent = block switch
                    {
                        MessageDefinition m => m.Text is not null,
                        RevealDefinition r => r.Text is not null,
                        LinkDefinition l => l.Label is not null && l.Url is not null,
                        VideoDefinition v => v.Label is not null && v.Url is not null,
                        SpotifyDefinition s => s.Label is not null && s.Url is not null,
                        EmailDefinition e => e.Subject is not null && e.Text is not null,
                        GiftDefinition g => g.Brand is not null && g.Message is not null && g.Amount is not null && g.GiftRef is not null,
                        TriviaDefinition t => t.Prompt is not null && t.CorrectChoiceId is not null && ValidDraftChoices(t.Choices) && ValidDraftHints(t.Hints),
                        PollDefinition p => p.Prompt is not null && ValidDraftChoices(p.Choices),
                        RiddleDefinition r => r.Prompt is not null && r.AcceptedAnswers is not null && r.AcceptedAnswers.Count <= 20 && r.AcceptedAnswers.All(a => a is not null) && ValidDraftHints(r.Hints),
                        ImageDefinition i => ValidDraftPhoto(i.Photo),
                        GalleryDefinition g => g.Photos is not null && g.Photos.Count <= 10 && g.Photos.All(ValidDraftPhoto),
                        _ => false
                    };
                    if (!fieldsPresent) throw new CalendarRuleException("A draft block is missing editable fields.");
                }
            }
        }
    }

    private static bool ValidDraftPhoto(Photo? photo) => photo is not null && photo.MediaId is not null && photo.Alt is not null;
    private static bool ValidDraftChoices(IReadOnlyList<Choice>? choices) => choices is not null && choices.Count <= 10 && choices.All(c => c is not null && c.Id is not null && c.Label is not null);
    private static bool ValidDraftHints(IReadOnlyList<Hint>? hints) => hints is null || hints.Count <= 20 && hints.All(h => h is not null && h.Text is not null);

    private async Task ValidatePublication(SeasonPublication content, CancellationToken ct)
    {
        await ValidateDraft(content, ct);
        try { SeasonValidator.Validate(content.Season, allowEmptyDays: true); }
        catch (InvalidDataException ex) { throw new CalendarRuleException(ex.Message); }
        var assigned = new HashSet<string>();
        var photos = new HashSet<string>();
        foreach (var calendar in content.Season.Calendars)
        foreach (var (date, day) in calendar.Days)
        foreach (var block in day.Blocks)
        {
            if (block is GiftDefinition gift)
            {
                var code = BoundGift(content.Gifts, calendar.RecipientId, options.Year, date.Day, gift);
                if (string.IsNullOrWhiteSpace(code) || code.Length > 1000)
                    throw new CalendarRuleException($"A gift on December {date.Day} requires a matching private code.");
                assigned.Add(gift.GiftRef);
            }
            foreach (var photo in DayRules.GetPhotos(block)) photos.Add(photo.MediaId);
        }
        if (content.Gifts.Keys.Any(key => !assigned.Contains(key))) throw new CalendarRuleException("Remove orphaned gift assignments before publishing.");
        foreach (var id in photos)
            if (!await media.Exists(id, ct)) throw new CalendarRuleException("A referenced photo has not been uploaded.");
    }

    // Retain the metadata field for clients from earlier releases. Opening a
    // door no longer freezes the whole day, and draft reads need no progress scan.
    private static Dictionary<string, int[]> EditableDays(PublishedSnapshot? published) =>
        published?.Content.Season.Calendars.ToDictionary(c => c.RecipientId, _ => Array.Empty<int>()) ?? new();

    private async Task ProtectProgress(SeasonPublication previous, SeasonPublication next, CancellationToken ct)
    {
        foreach (var calendar in previous.Season.Calendars)
        {
            var updated = next.Season.Calendars.FirstOrDefault(c => c.RecipientId == calendar.RecipientId);
            var changes = calendar.Days.Where(pair =>
            {
                var after = updated?.Days.GetValueOrDefault(pair.Key);
                return !Same(pair.Value, after) || pair.Value.Blocks.OfType<GiftDefinition>().Any(g =>
                    previous.Gifts.GetValueOrDefault(g.GiftRef) != next.Gifts.GetValueOrDefault(g.GiftRef));
            }).ToArray();
            if (changes.Length == 0) continue;
            var account = await accounts.FindRecipient(calendar.RecipientId, ct);
            if (account is null) throw new CalendarRuleException("Cannot change a calendar whose recipient no longer exists.");
            foreach (var (date, before) in changes)
            {
                var key = $"progress/{account.Id}/{options.Year}/{account.ProgressVersion}/{date.Day:D2}.json";
                var progress = (await blobs.Read<DayProgress>("state", key, ct))?.Value;
                if (progress?.FirstOpenedAt is null) continue;
                var after = updated?.Days.GetValueOrDefault(date);
                foreach (var block in before.Blocks)
                {
                    var replacement = after?.Blocks.FirstOrDefault(b => b.Id == block.Id);
                    var interacted = progress.Challenges.ContainsKey(block.Id) || progress.StartedVideoBlocks.Contains(block.Id)
                        || progress.SentEmailBlocks.Contains(block.Id);
                    // An email might have been accepted before its saved progress
                    // was updated. The delivery claim also protects that block.
                    if (block is EmailDefinition && !interacted)
                        interacted = await blobs.Read<EmailDelivery>("state", DeliveryCoordinator.Key(DeliveryCoordinator.Id("content", key + "/" + block.Id)), ct) is not null;
                    // Increasing a retry budget preserves every recorded attempt
                    // and already-earned reward. Other interaction changes remain
                    // protected, including decreasing the limit or changing answers.
                    var moreAttempts = block is ChallengeDefinition original && replacement is ChallengeDefinition revised
                        && revised.MaxAttempts > original.MaxAttempts
                        && Same(block, revised with { MaxAttempts = original.MaxAttempts });
                    if (interacted && !Same(block, replacement) && !moreAttempts)
                        throw new CalendarRuleException($"December {date.Day}: {account.DisplayName} has already interacted with a {block.GetType().Name.Replace("Definition", "").ToLowerInvariant()} item. Keep that item unchanged (you may increase a riddle or trivia retry limit); you can edit the rest of the door.");
                    if (block is GiftDefinition gift && DayRules.IsVisible(gift, progress)
                        && (replacement is not GiftDefinition newGift || previous.Gifts.GetValueOrDefault(gift.GiftRef) != next.Gifts.GetValueOrDefault(newGift.GiftRef)))
                        throw new CalendarRuleException($"December {date.Day}: {account.DisplayName} has already received access to a gift. Keep its gift code unchanged; you can edit the rest of the door.");
                }
                // Removed items may leave historical progress behind. Reusing
                // their IDs for another action must not inherit that history.
                if (after is not null && after.Blocks.Any(b => !before.Blocks.Any(old => old.Id == b.Id) &&
                    (progress.Challenges.ContainsKey(b.Id) || progress.StartedVideoBlocks.Contains(b.Id) || progress.SentEmailBlocks.Contains(b.Id))))
                    throw new CalendarRuleException($"December {date.Day}: use a new item rather than reusing an old item with saved progress.");
            }
        }

        static bool Same<T>(T before, T? after) => JsonSerializer.Serialize(before, Json) == JsonSerializer.Serialize(after, Json);
    }
}
