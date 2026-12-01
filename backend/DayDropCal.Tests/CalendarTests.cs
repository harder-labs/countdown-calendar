using System.Text.Json;
using DayDropCal.Core;
using DayDropCal.Api.Private;
using Xunit;

namespace DayDropCal.Tests;

public sealed class CalendarTests
{
    private static Season Sample() => SeasonLoader.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-season.json")));
    private static DayDefinition Day(int day) => Sample().Calendars.Single().Days[new DateOnly(2026, 12, day)];
    private static string Gift(GiftDefinition _) => "DEMO-NOT-REDEEMABLE";

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/example", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/example", true)]
    [InlineData("https://web.push.apple.com/example", true)]
    [InlineData("https://example.test/push", false)]
    [InlineData("http://fcm.googleapis.com/example", false)]
    public void PushDestinationsAreLimitedToSupportedProviders(string url, bool expected) => Assert.Equal(expected, CalendarPush.ValidEndpoint(url));

    [Fact]
    public void DemoHasTwentyFourDays() => Assert.Equal(24, Sample().Calendars.Single().Days.Count);

    [Fact]
    public void UsesRecipientLocalMidnightAndCutoff()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
        var before = Availability.LocalDate(DateTimeOffset.Parse("2026-12-01T05:59:59Z"), zone);
        var after = Availability.LocalDate(DateTimeOffset.Parse("2026-12-01T06:00:00Z"), zone);
        var cutoff = new DateOnly(2026, 12, 31);
        Assert.False(Availability.IsAvailable(2026, 1, before, cutoff));
        Assert.True(Availability.IsAvailable(2026, 1, after, cutoff));
        Assert.False(Availability.IsAvailable(2026, 2, after, cutoff));
        Assert.False(Availability.IsAvailable(2026, 25, cutoff, cutoff));
        Assert.True(Availability.IsAvailable(2026, 1, cutoff, cutoff));
        Assert.False(Availability.IsAvailable(2026, 1, cutoff.AddDays(1), cutoff));
    }

    [Fact]
    public void HiddenGiftAndAnswerKeyNeverAppearInProjection()
    {
        var day = Day(5); var progress = new DayProgress();
        var visible = DayRules.Project(day, progress, _ => throw new Exception("Hidden gift resolved!"));
        var json = JsonSerializer.Serialize(visible, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("correctChoiceId", json);
        Assert.DoesNotContain("Imaginary Cocoa", json);
        Assert.DoesNotContain("demo-cocoa", json);
        Assert.DoesNotContain("gift", visible.Select(b => b.Type));
    }

    [Fact]
    public void WrongAnswerDoesNotUnlockGiftAndRetryDoesNotDoubleCount()
    {
        var day = Day(5); var progress = new DayProgress();
        var request = new AttemptRequest(Guid.NewGuid(), "four", null);
        Assert.Equal(new AttemptResult("incorrect", 4), DayRules.Attempt(day, progress, "trivia", request));
        Assert.Equal(new AttemptResult("incorrect", 4), DayRules.Attempt(day, progress, "trivia", request));
        Assert.DoesNotContain(DayRules.Project(day, progress, Gift), b => b.Type == "gift");
        Assert.Throws<CalendarRuleException>(() => DayRules.Attempt(day, progress, "trivia", new(Guid.NewGuid(), "invalid", null)));
        Assert.Single(progress.Challenges["trivia"].Outcomes);
    }

    [Fact]
    public void CompletionIsStickyAndSameGiftRemainsAvailable()
    {
        var day = Day(5); var progress = new DayProgress();
        var request = new AttemptRequest(Guid.NewGuid(), "six", null);
        Assert.Equal("correct", DayRules.Attempt(day, progress, "trivia", request).Outcome);
        Assert.Equal("correct", DayRules.Attempt(day, progress, "trivia", request).Outcome);
        Assert.Equal("completed", DayRules.Attempt(day, progress, "trivia", new(Guid.NewGuid(), "four", null)).Outcome);
        Assert.Single(progress.Challenges["trivia"].Outcomes);
        Assert.Equal("DEMO-NOT-REDEEMABLE", DayRules.Project(day, progress, Gift).Single(b => b.Type == "gift").Code);
    }

    [Fact]
    public void PollUnlocksRiddleWhichUnlocksMessage()
    {
        var day = Day(3); var progress = new DayProgress();
        Assert.Throws<CalendarRuleException>(() => DayRules.Attempt(day, progress, "riddle", new(Guid.NewGuid(), null, "snow")));
        Assert.DoesNotContain(DayRules.Project(day, progress, Gift), b => b.Type == "riddle");
        DayRules.Attempt(day, progress, "winter-choice", new(Guid.NewGuid(), "cocoa", null));
        Assert.Equal("cocoa", DayRules.Project(day, progress, Gift).Single(b => b.Type == "poll").SelectedChoice);
        Assert.DoesNotContain(DayRules.Project(day, progress, Gift), b => b.Id == "surprise");
        Assert.Equal("correct", DayRules.Attempt(day, progress, "riddle", new(Guid.NewGuid(), null, "  A   SNOWFLAKE  ")).Outcome);
        Assert.Contains(DayRules.Project(day, progress, Gift), b => b.Id == "surprise");
    }

    [Theory]
    [InlineData("snowflake", " SNOWFLAKE! ", true)]
    [InlineData("snowflake", "snowflkae", true)]
    [InlineData("snowflake", "snow flake", true)]
    [InlineData("snowflake", "snowflak", true)]
    [InlineData("snowflake", "rainbow", false)]
    [InlineData("snow", "sno", true)]
    [InlineData("snow", "sand", false)]
    [InlineData("yes", "yep", false)]
    [InlineData("café", "CAFE!", true)]
    [InlineData("snow", "...", false)]
    public void RiddleAnswersTolerateSmallSpellingDifferences(string expected, string actual, bool matches)
        => Assert.Equal(matches, RiddleAnswers.Match(expected, actual));

    [Fact]
    public void EmailDispatchUnlocksContentWithoutDeliveryConfirmation()
    {
        var day = Day(4); var progress = new DayProgress();
        Assert.Empty(DayRules.EligibleEmails(day, progress));
        Assert.Throws<CalendarRuleException>(() => DayRules.MarkEmailSent(day, progress, "demo-email"));
        progress.FirstOpenedAt = DateTimeOffset.UtcNow;
        Assert.Single(DayRules.EligibleEmails(day, progress));
        var before = DayRules.Project(day, progress, Gift);
        Assert.False(before.Single(b => b.Type == "email").EmailSent);
        Assert.DoesNotContain(before, b => b.Id == "after-email");
        Assert.DoesNotContain("fictional winter note", JsonSerializer.Serialize(before));

        DayRules.MarkEmailSent(day, progress, "demo-email");
        DayRules.MarkEmailSent(day, progress, "demo-email");
        Assert.Empty(DayRules.EligibleEmails(day, progress));
        Assert.Single(progress.SentEmailBlocks);
        Assert.True(DayRules.Project(day, progress, Gift).Single(b => b.Type == "email").EmailSent);
        Assert.Contains(DayRules.Project(day, progress, Gift), b => b.Id == "after-email");
    }

    [Fact]
    public void ProgressRoundTripsThroughJsonForFutureBlobPersistence()
    {
        var progress = new DayProgress { FirstOpenedAt = DateTimeOffset.UtcNow };
        var day = Day(5);
        var request = new AttemptRequest(Guid.NewGuid(), "six", null);
        DayRules.Attempt(day, progress, "trivia", request);
        progress.SentEmailBlocks.Add("demo-email");
        var restored = JsonSerializer.Deserialize<DayProgress>(JsonSerializer.Serialize(progress))!;
        Assert.Equal(progress.FirstOpenedAt, restored.FirstOpenedAt);
        Assert.Contains("demo-email", restored.SentEmailBlocks);
        Assert.True(restored.Challenges["trivia"].Completed);
        Assert.Equal("correct", DayRules.Attempt(day, restored, "trivia", request).Outcome);
        Assert.Contains(DayRules.Project(day, restored, Gift), b => b.Type == "gift");
    }

    [Fact]
    public void ExhaustedChallengeCannotBeRetriedWithNewId()
    {
        var day = Day(5); var progress = new DayProgress();
        for (int i = 0; i < 5; i++) DayRules.Attempt(day, progress, "trivia", new(Guid.NewGuid(), "four", null));
        Assert.Throws<CalendarRuleException>(() => DayRules.Attempt(day, progress, "trivia", new(Guid.NewGuid(), "six", null)));
        Assert.Equal(0, DayRules.Project(day, progress, Gift).Single(b => b.Id == "trivia").AttemptsRemaining);
    }

    [Fact]
    public void RejectsForwardGateAndUnknownJsonProperties()
    {
        var season = Sample(); var calendar = season.Calendars.Single();
        var days = calendar.Days.ToDictionary();
        days[new DateOnly(2026, 12, 5)] = new DayDefinition([new MessageDefinition("early", "trivia", "Hidden"), Day(5).Blocks[1]]);
        Assert.Throws<InvalidDataException>(() => SeasonValidator.Validate(season with { Calendars = [calendar with { Days = days }] }));
        Assert.Throws<JsonException>(() => SeasonLoader.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo-season.json")).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"unknown\": true")));
    }

    [Fact]
    public void RichTextRendersOnlyAllowlistedFormatting()
    {
        var html = RichText.Render("**A surprise**\n\n- One\n- Two\n\n![photo](https://example.test/image.png)\n\n<html><b>Raw HTML</b></html>", "markdown")!;
        Assert.Contains("<strong>A surprise</strong>", html);
        Assert.Contains("<li>One</li>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<html>", html);
        Assert.DoesNotContain("src=", html);
        Assert.Null(RichText.Render("Plain text", null));
    }
}
