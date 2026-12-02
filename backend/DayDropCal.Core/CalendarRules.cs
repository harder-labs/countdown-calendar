namespace DayDropCal.Core;

public static class Availability
{
    public static DateOnly LocalDate(DateTimeOffset utc, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);
    public static bool IsAvailable(int year, int day, DateOnly localDate, DateOnly cutoff) => day is >= 1 and <= 24 && localDate >= new DateOnly(year, 12, day) && localDate <= cutoff;
}

public sealed class DayProgress
{
    public DateTimeOffset? FirstOpenedAt { get; set; }
    public Dictionary<string, ChallengeProgress> Challenges { get; init; } = new();
    public HashSet<string> SentEmailBlocks { get; init; } = new();
    public HashSet<string> StartedVideoBlocks { get; init; } = new();
}

public sealed class ChallengeProgress
{
    public bool Completed { get; set; }
    public string? SelectedChoice { get; set; }
    public Dictionary<Guid, string> Outcomes { get; init; } = new();
}

public sealed record AttemptRequest(Guid RequestId, string? ChoiceId, string? TextAnswer);
public sealed record AttemptResult(string Outcome, int AttemptsRemaining);
public sealed record VisiblePhoto(string Url, string Alt, string? Caption);
public sealed record VisibleBlock(string Id, string Type, string? Text = null, string? Label = null, string? Url = null,
    string? Prompt = null, IReadOnlyList<Choice>? Choices = null, bool? Completed = null, int? AttemptsRemaining = null,
    string? Hint = null, bool? HasReward = null, string? SelectedChoice = null,
    string? Brand = null, string? Amount = null, string? Code = null, bool? EmailSent = null, string? Html = null, IReadOnlyList<VisiblePhoto>? Photos = null,
    string? DemoEmailSubject = null, string? DemoEmailText = null, string? EmbedUrl = null, string? Provider = null, bool? AutoPlay = null);

public static class DayRules
{
    public static bool IsVisible(BlockDefinition block, DayProgress progress) => block.Requires is null
        || progress.SentEmailBlocks.Contains(block.Requires)
        || progress.StartedVideoBlocks.Contains(block.Requires)
        || progress.Challenges.TryGetValue(block.Requires, out var prerequisite) && prerequisite.Completed;

    public static IEnumerable<EmailDefinition> EligibleEmails(DayDefinition day, DayProgress progress) => day.Blocks
        .OfType<EmailDefinition>().Where(email => progress.FirstOpenedAt is not null && IsVisible(email, progress) && !progress.SentEmailBlocks.Contains(email.Id));

    // Called by the sender after dispatch, never by an unauthenticated client or a delivery receipt.
    public static void MarkEmailSent(DayDefinition day, DayProgress progress, string id)
    {
        if (progress.FirstOpenedAt is null || !day.Blocks.OfType<EmailDefinition>().Any(email => email.Id == id && IsVisible(email, progress)))
            throw new CalendarRuleException("Email is not available to send.", 409);
        progress.SentEmailBlocks.Add(id);
    }

    // Playback is an interaction, not proof the recipient watched the video.
    // The report is idempotent and only accepted for a visible video in an opened door.
    public static bool MarkVideoStarted(DayDefinition day, DayProgress progress, string id)
    {
        if (progress.FirstOpenedAt is null || !day.Blocks.OfType<VideoDefinition>().Any(v => v.Id == id && IsVisible(v, progress)))
            throw new CalendarRuleException("This video is not available.", 409);
        return progress.StartedVideoBlocks.Add(id);
    }

    public static IReadOnlyList<VisibleBlock> Project(DayDefinition day, DayProgress progress, Func<GiftDefinition, string?> resolveGift,
        Func<string, int, Photo, string>? mediaUrl = null)
    {
        return day.Blocks.Where(b => IsVisible(b, progress)).Select(block =>
        {
            progress.Challenges.TryGetValue(block.Id, out var state);
            var completed = state?.Completed ?? false;
            var attempts = state?.Outcomes.Count ?? 0;
            var reward = day.Blocks.Any(b => b.Requires == block.Id);
            return block switch
            {
                MessageDefinition m => new VisibleBlock(m.Id, "message", Text: m.Format == "markdown" ? null : m.Text, Html: RichText.Render(m.Text, m.Format)),
                LinkDefinition l => new VisibleBlock(l.Id, "link", Label: l.Label, Url: l.Url),
                VideoDefinition v => Media(v.Id, "video", v.Label, EmbeddedMedia.Video(v.Url), v.AutoPlay) with { Completed = progress.StartedVideoBlocks.Contains(v.Id), HasReward = reward },
                SpotifyDefinition s => Media(s.Id, "spotify", s.Label, EmbeddedMedia.Spotify(s.Url), s.AutoPlay),
                TriviaDefinition t => new VisibleBlock(t.Id, "trivia", Prompt: t.Prompt, Choices: t.Choices, Completed: completed, AttemptsRemaining: t.MaxAttempts - attempts, Hint: GetHint(t, attempts, completed), HasReward: reward),
                PollDefinition p => new VisibleBlock(p.Id, "poll", Prompt: p.Prompt, Choices: p.Choices, Completed: completed, SelectedChoice: state?.SelectedChoice, HasReward: reward),
                RiddleDefinition r => new VisibleBlock(r.Id, "riddle", Prompt: r.Prompt, Completed: completed, AttemptsRemaining: r.MaxAttempts - attempts, Hint: GetHint(r, attempts, completed), HasReward: reward),
                GiftDefinition g => new VisibleBlock(g.Id, "gift", Text: g.Message, Brand: g.Brand, Amount: g.Amount, Code: resolveGift(g)),
                EmailDefinition e => new VisibleBlock(e.Id, "email", EmailSent: progress.SentEmailBlocks.Contains(e.Id), HasReward: reward),
                ImageDefinition image => new VisibleBlock(image.Id, "image", Photos: Photos(image)),
                GalleryDefinition gallery => new VisibleBlock(gallery.Id, "gallery", Photos: Photos(gallery)),
                RevealDefinition reveal => new VisibleBlock(reveal.Id, "reveal", Text: reveal.Text),
                _ => throw new InvalidDataException("Unknown block type.")
            };
        }).ToArray();
        static VisibleBlock Media(string id, string type, string label, EmbeddedMediaLink? link, bool autoPlay)
        {
            if (link is null) throw new InvalidDataException("Invalid embedded media link.");
            return new(id, type, Label: label, Url: link.Url, EmbedUrl: link.EmbedUrl, Provider: link.Provider, AutoPlay: autoPlay ? true : null);
        }
        IReadOnlyList<VisiblePhoto> Photos(BlockDefinition block) => GetPhotos(block)
            .Select((photo, index) => new VisiblePhoto(mediaUrl?.Invoke(block.Id, index, photo) ?? "", photo.Alt, photo.Caption)).ToArray();
    }

    public static IReadOnlyList<Photo> GetPhotos(BlockDefinition block) => block switch
    {
        ImageDefinition image => [image.Photo], GalleryDefinition gallery => gallery.Photos, _ => []
    };

    public static AttemptResult Attempt(DayDefinition day, DayProgress progress, string id, AttemptRequest request)
    {
        var block = day.Blocks.FirstOrDefault(b => b.Id == id && IsVisible(b, progress));
        if (block is not (ChallengeDefinition or PollDefinition)) throw new CalendarRuleException("This challenge is not available.", 404);
        if (request.RequestId == Guid.Empty) throw new CalendarRuleException("A request ID is required.");
        var max = block is ChallengeDefinition challenge ? challenge.MaxAttempts : 1;
        progress.Challenges.TryGetValue(id, out var state);
        if (state?.Outcomes.TryGetValue(request.RequestId, out var previous) == true) return new(previous, max - state.Outcomes.Count);
        if (state?.Completed == true) return new("completed", max - state.Outcomes.Count);
        if (state?.Outcomes.Count >= max) throw new CalendarRuleException("No attempts remain.", 409);
        var correct = block switch
        {
            TriviaDefinition t when request.TextAnswer is null && t.Choices.Any(c => c.Id == request.ChoiceId) => request.ChoiceId == t.CorrectChoiceId,
            PollDefinition p when request.TextAnswer is null && p.Choices.Any(c => c.Id == request.ChoiceId) => true,
            RiddleDefinition r when request.ChoiceId is null && request.TextAnswer is { Length: > 0 and <= 256 } answer && !string.IsNullOrWhiteSpace(answer) => r.AcceptedAnswers.Any(a => RiddleAnswers.Match(a, answer)),
            _ => throw new CalendarRuleException("Choose a valid answer.")
        };
        state ??= new ChallengeProgress();
        var outcome = correct ? "correct" : "incorrect";
        state.Outcomes.Add(request.RequestId, outcome);
        state.Completed = correct;
        if (block is PollDefinition) state.SelectedChoice = request.ChoiceId;
        progress.Challenges[id] = state;
        return new(outcome, max - state.Outcomes.Count);
    }

    private static string? GetHint(ChallengeDefinition challenge, int attempts, bool completed) => completed ? null : challenge.Hints?.Where(h => attempts >= h.AfterAttempts).OrderByDescending(h => h.AfterAttempts).FirstOrDefault()?.Text;
}
