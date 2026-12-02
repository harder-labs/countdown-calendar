using System.Text.RegularExpressions;

namespace DayDropCal.Core;

public static partial class SeasonValidator
{
    [GeneratedRegex("^[a-zA-Z0-9_-]{1,64}$")]
    private static partial Regex ValidId();

    public static void Validate(Season season, bool allowEmptyDays = false)
    {
        Require(season.SchemaVersion == 1 && season.Year is >= 2000 and <= 9998, "Unsupported schema or year.");
        Require(season.Calendars is { Count: > 0 and <= 100 }, "A season must have 1–100 calendars.");
        var recipients = new HashSet<string>();
        var gifts = new HashSet<string>();
        foreach (var calendar in season.Calendars)
        {
            if (calendar is null) throw new InvalidDataException("Calendar cannot be null.");
            Require(Id(calendar.RecipientId) && recipients.Add(calendar.RecipientId), "Invalid or duplicate recipient ID.");
            Require(calendar.Days is { Count: 24 }, "Each calendar must have exactly 24 days.");
            for (var day = 1; day <= 24; day++)
            {
                Require(calendar.Days.TryGetValue(new DateOnly(season.Year, 12, day), out var definition), $"Missing December {day}.");
                try { ValidateDay(definition!, gifts, allowEmptyDays); }
                catch (InvalidDataException ex) { throw new InvalidDataException($"Calendar {calendar.RecipientId}, December {day}: {ex.Message}", ex); }
            }
        }
    }

    public static void ValidateDay(DayDefinition day) => ValidateDay(day, new HashSet<string>());

    private static void ValidateDay(DayDefinition day, HashSet<string> gifts, bool allowEmptyDays = false)
    {
        if (day is null) throw new InvalidDataException("Day cannot be null.");
        Require(day.Blocks is { Count: <= 40 } && (allowEmptyDays || day.Blocks.Count > 0), "A day needs 1–40 blocks.");
        var seen = new HashSet<string>();
        var prerequisites = new HashSet<string>();
        foreach (var block in day.Blocks)
        {
            if (block is null) throw new InvalidDataException("Block cannot be null.");
            Require(Id(block.Id) && seen.Add(block.Id), "Invalid or duplicate block ID.");
            Require(block.Requires is null || prerequisites.Contains(block.Requires), "A gate must reference an earlier challenge, video or email in the same day.");
            switch (block)
            {
                case MessageDefinition message:
                    Require(Text(message.Text) && ValidFormat(message.Format), "Message text and valid formatting are required.");
                    break;
                case LinkDefinition link:
                    Require(Text(link.Label) && Uri.TryCreate(link.Url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && string.IsNullOrEmpty(uri.UserInfo), "Links need a label and HTTPS URL.");
                    break;
                case VideoDefinition video:
                    Require(Text(video.Label, 200) && EmbeddedMedia.Video(video.Url) is not null, "Video needs a title and a YouTube, Vimeo or direct HTTPS video file link.");
                    prerequisites.Add(block.Id);
                    break;
                case SpotifyDefinition spotify:
                    Require(Text(spotify.Label, 200) && EmbeddedMedia.Spotify(spotify.Url) is not null, "Spotify track needs a title and a Spotify song sharing link.");
                    break;
                case TriviaDefinition trivia:
                    ValidateChallenge(trivia);
                    ValidateChoices(trivia.Choices);
                    Require(trivia.Choices.Any(c => c.Id == trivia.CorrectChoiceId), "Correct choice does not exist.");
                    prerequisites.Add(block.Id);
                    break;
                case PollDefinition poll:
                    Require(Text(poll.Prompt), "Poll prompt is required.");
                    ValidateChoices(poll.Choices);
                    prerequisites.Add(block.Id);
                    break;
                case RiddleDefinition riddle:
                    ValidateChallenge(riddle);
                    Require(riddle.AcceptedAnswers is { Count: > 0 and <= 20 } && riddle.AcceptedAnswers.All(a => Text(a, 256) && RiddleAnswers.Normalize(a).Length > 0), "Riddle needs accepted answers.");
                    prerequisites.Add(block.Id);
                    break;
                case GiftDefinition gift:
                    Require(Text(gift.Brand) && Text(gift.Message) && Text(gift.Amount) && Id(gift.GiftRef) && gifts.Add(gift.GiftRef), "Gift details and a unique reference are required.");
                    break;
                case EmailDefinition email:
                    Require(Text(email.Subject, 200) && Text(email.Text) && ValidFormat(email.Format), "Email subject and body are required.");
                    prerequisites.Add(block.Id);
                    break;
                case ImageDefinition image:
                    Require(ValidPhoto(image.Photo), "Image requires a private media ID and alt text.");
                    break;
                case GalleryDefinition gallery:
                    Require(gallery.Photos is { Count: > 0 and <= 10 } && gallery.Photos.All(ValidPhoto), "Gallery requires 1–10 valid photos.");
                    break;
                case RevealDefinition reveal:
                    Require(Text(reveal.Text), "Reveal heading is required.");
                    break;
                default: throw new InvalidDataException("Unknown block type.");
            }
        }
    }

    private static void ValidateChallenge(ChallengeDefinition challenge)
    {
        Require(Text(challenge.Prompt) && challenge.MaxAttempts is >= 1 and <= 20, "Challenge requires a prompt and 1–20 attempts.");
        Require(challenge.Hints is null || (challenge.Hints.Count <= 20 && challenge.Hints.All(h => h is not null && h.AfterAttempts >= 1 && h.AfterAttempts <= challenge.MaxAttempts && Text(h.Text))), "Invalid hints.");
    }

    private static void ValidateChoices(IReadOnlyList<Choice> choices) => Require(choices is { Count: >= 2 and <= 10 } && choices.All(c => c is not null && Id(c.Id) && Text(c.Label)) && choices.Select(c => c.Id).Distinct().Count() == choices.Count, "Choices must have unique IDs and labels.");
    private static bool Id(string? value) => value is not null && ValidId().IsMatch(value);
    private static bool ValidFormat(string? format) => format is null or "plain" or "markdown";
    public static bool ValidMediaId(string? value) => value is not null && Guid.TryParseExact(value, "N", out _) && value == value.ToLowerInvariant();
    private static bool ValidPhoto(Photo? photo) => photo is not null && ValidMediaId(photo.MediaId) && Text(photo.Alt, 300) && (photo.Caption is null || photo.Caption.Length <= 1000);
    private static bool Text(string? value, int max = 8000) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
}
