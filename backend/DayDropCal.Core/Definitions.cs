using System.Text.Json;
using System.Text.Json.Serialization;

namespace DayDropCal.Core;

public sealed record Season(int SchemaVersion, int Year, IReadOnlyList<CalendarDefinition> Calendars);
public sealed record CalendarDefinition(string RecipientId, IReadOnlyDictionary<DateOnly, DayDefinition> Days);
public sealed record DayDefinition(IReadOnlyList<BlockDefinition> Blocks);
public sealed record Choice(string Id, string Label);
public sealed record Hint(int AfterAttempts, string Text);
public sealed record Photo(string MediaId, string Alt, string? Caption = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(MessageDefinition), "message")]
[JsonDerivedType(typeof(LinkDefinition), "link")]
[JsonDerivedType(typeof(VideoDefinition), "video")]
[JsonDerivedType(typeof(SpotifyDefinition), "spotify")]
[JsonDerivedType(typeof(TriviaDefinition), "trivia")]
[JsonDerivedType(typeof(PollDefinition), "poll")]
[JsonDerivedType(typeof(RiddleDefinition), "riddle")]
[JsonDerivedType(typeof(GiftDefinition), "gift")]
[JsonDerivedType(typeof(EmailDefinition), "email")]
[JsonDerivedType(typeof(ImageDefinition), "image")]
[JsonDerivedType(typeof(GalleryDefinition), "gallery")]
[JsonDerivedType(typeof(RevealDefinition), "reveal")]
public abstract record BlockDefinition(string Id, string? Requires);
public sealed record MessageDefinition(string Id, string? Requires, string Text, string? Format = null) : BlockDefinition(Id, Requires);
public sealed record LinkDefinition(string Id, string? Requires, string Label, string Url) : BlockDefinition(Id, Requires);
public sealed record VideoDefinition(string Id, string? Requires, string Label, string Url, bool AutoPlay = false) : BlockDefinition(Id, Requires);
public sealed record SpotifyDefinition(string Id, string? Requires, string Label, string Url, bool AutoPlay = false) : BlockDefinition(Id, Requires);
public abstract record ChallengeDefinition(string Id, string? Requires, string Prompt, int MaxAttempts, IReadOnlyList<Hint>? Hints) : BlockDefinition(Id, Requires);
public sealed record TriviaDefinition(string Id, string? Requires, string Prompt, IReadOnlyList<Choice> Choices, string CorrectChoiceId, int MaxAttempts = 10, IReadOnlyList<Hint>? Hints = null) : ChallengeDefinition(Id, Requires, Prompt, MaxAttempts, Hints);
public sealed record PollDefinition(string Id, string? Requires, string Prompt, IReadOnlyList<Choice> Choices) : BlockDefinition(Id, Requires);
public sealed record RiddleDefinition(string Id, string? Requires, string Prompt, IReadOnlyList<string> AcceptedAnswers, int MaxAttempts = 10, IReadOnlyList<Hint>? Hints = null) : ChallengeDefinition(Id, Requires, Prompt, MaxAttempts, Hints);
public sealed record GiftDefinition(string Id, string? Requires, string Brand, string Message, string Amount, string GiftRef) : BlockDefinition(Id, Requires);
public sealed record EmailDefinition(string Id, string? Requires, string Subject, string Text, string? Format = null) : BlockDefinition(Id, Requires);
public sealed record ImageDefinition(string Id, string? Requires, Photo Photo) : BlockDefinition(Id, Requires);
public sealed record GalleryDefinition(string Id, string? Requires, IReadOnlyList<Photo> Photos) : BlockDefinition(Id, Requires);
public sealed record RevealDefinition(string Id, string? Requires, string Text) : BlockDefinition(Id, Requires);
public sealed record GiftAssignment(string RecipientId, DateOnly Date, string BlockId, string Code);
public sealed record SeasonPublication(Season Season, Dictionary<string, GiftAssignment> Gifts);

public static class SeasonLoader
{
    public static Season Read(string json)
    {
        if (json.Length > 1_000_000) throw new InvalidDataException("Season exceeds the size limit.");
        var season = JsonSerializer.Deserialize<Season>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            PropertyNameCaseInsensitive = false,
            AllowOutOfOrderMetadataProperties = true,
            RespectNullableAnnotations = true,
        }) ?? throw new InvalidDataException("A season is required.");
        SeasonValidator.Validate(season);
        return season;
    }
}
