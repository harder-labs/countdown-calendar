using DayDropCal.Core;
using Xunit;

namespace DayDropCal.Tests;

public sealed class EmbeddedMediaTests
{
    [Theory]
    [InlineData("https://youtu.be/M7lc1UVf-VE?si=share")]
    [InlineData("https://www.youtube.com/watch?v=M7lc1UVf-VE")]
    [InlineData("https://m.youtube.com/shorts/M7lc1UVf-VE")]
    public void YouTubeSharingLinksUsePrivacyEnhancedPlayer(string url)
    {
        var media = Assert.IsType<EmbeddedMediaLink>(EmbeddedMedia.Video(url));
        Assert.Equal("YouTube", media.Provider);
        Assert.Equal("https://www.youtube-nocookie.com/embed/M7lc1UVf-VE", media.EmbedUrl);
        Assert.Equal("https://www.youtube.com/watch?v=M7lc1UVf-VE", media.Url);
    }

    [Theory]
    [InlineData("https://vimeo.com/12345678/abc123")]
    [InlineData("https://player.vimeo.com/video/12345678?h=abc123")]
    public void VimeoPreservesUnlistedShareHash(string url)
    {
        var media = Assert.IsType<EmbeddedMediaLink>(EmbeddedMedia.Video(url));
        Assert.Equal("https://player.vimeo.com/video/12345678?h=abc123", media.EmbedUrl);
        Assert.Equal("https://vimeo.com/12345678/abc123", media.Url);
    }

    [Theory]
    [InlineData("https://open.spotify.com/track/0Lr4kGOYn9l83EjuK6cZFQ?si=sample")]
    [InlineData("https://open.spotify.com/intl-de/track/0Lr4kGOYn9l83EjuK6cZFQ")]
    public void SpotifySharingLinksUseTrackPlayer(string url)
    {
        var media = Assert.IsType<EmbeddedMediaLink>(EmbeddedMedia.Spotify(url));
        Assert.Equal("https://open.spotify.com/embed/track/0Lr4kGOYn9l83EjuK6cZFQ", media.EmbedUrl);
        Assert.Equal("https://open.spotify.com/track/0Lr4kGOYn9l83EjuK6cZFQ", media.Url);
    }

    [Fact]
    public void StaticHttpsVideoFileUsesNativePlayer()
    {
        const string url = "https://media.example.test/winter.mp4?sample=1";
        var media = Assert.IsType<EmbeddedMediaLink>(EmbeddedMedia.Video(url));
        Assert.Equal("Video file", media.Provider);
        Assert.Equal(url, media.Url);
        Assert.Null(media.EmbedUrl);
    }

    [Theory]
    [InlineData("http://example.test/sample.mp4")]
    [InlineData("https://example.test/ordinary-page")]
    [InlineData("https://open.spotify.com/playlist/0Lr4kGOYn9l83EjuK6cZFQ")]
    public void UnsupportedSharingLinksAreNotRenderedAsFrames(string url)
    {
        Assert.Null(EmbeddedMedia.Video(url));
        Assert.Null(EmbeddedMedia.Spotify(url));
    }

    [Fact]
    public void MediaLinksRemainHiddenUntilEarlierChallengeIsCompleted()
    {
        var day = new DayDefinition([
            new PollDefinition("poll", null, "Choose a treat", [new("a","Tea"),new("b","Cocoa")]),
            new VideoDefinition("video", "poll", "A movie", "https://youtu.be/M7lc1UVf-VE"),
            new SpotifyDefinition("song", "poll", "A song", "https://open.spotify.com/track/0Lr4kGOYn9l83EjuK6cZFQ")
        ]);
        SeasonValidator.ValidateDay(day);
        var progress = new DayProgress();
        Assert.Single(DayRules.Project(day, progress, _=>null));
        DayRules.Attempt(day, progress, "poll", new(Guid.NewGuid(), "a", null));
        var blocks = DayRules.Project(day, progress, _=>null);
        Assert.Equal(3, blocks.Count);
        Assert.Equal("YouTube", blocks[1].Provider);
        Assert.Equal("Spotify", blocks[2].Provider);
        Assert.Throws<InvalidDataException>(() => SeasonValidator.ValidateDay(new DayDefinition([new VideoDefinition("bad", null, "Sample", "https://example.test/webpage")])));
    }

    [Fact]
    public void AVisibleStartedVideoUnlocksFollowingItemsAndPersistsIdempotently()
    {
        var day = new DayDefinition([
            new PollDefinition("poll", null, "Choose a treat", [new("a","Tea"),new("b","Cocoa")]),
            new VideoDefinition("video", "poll", "A movie", "https://example.test/clip.mp4", true),
            new EmailDefinition("mail", "video", "A surprise", "Hello"),
            new RevealDefinition("reward", "mail", "Another surprise"),
            new SpotifyDefinition("song", "video", "A song", "https://open.spotify.com/track/0Lr4kGOYn9l83EjuK6cZFQ", true)
        ]);
        SeasonValidator.ValidateDay(day);
        var progress = new DayProgress();
        Assert.Throws<CalendarRuleException>(() => DayRules.MarkVideoStarted(day, progress, "video"));
        progress.FirstOpenedAt = DateTimeOffset.UtcNow;
        Assert.Throws<CalendarRuleException>(() => DayRules.MarkVideoStarted(day, progress, "video"));
        DayRules.Attempt(day, progress, "poll", new(Guid.NewGuid(), "a", null));
        var before = DayRules.Project(day, progress, _=>null);
        Assert.Equal(2, before.Count);
        Assert.True(before[1].AutoPlay);
        Assert.True(before[1].HasReward);
        Assert.False(before[1].Completed);
        Assert.True(DayRules.MarkVideoStarted(day, progress, "video"));
        Assert.False(DayRules.MarkVideoStarted(day, progress, "video"));
        Assert.Throws<CalendarRuleException>(() => DayRules.MarkVideoStarted(day, progress, "song"));
        Assert.Single(DayRules.EligibleEmails(day, progress));
        DayRules.MarkEmailSent(day, progress, "mail");
        var after = DayRules.Project(day, progress, _=>null);
        Assert.Equal(5, after.Count);
        Assert.True(after[1].Completed);
        Assert.True(after[4].AutoPlay);
        Assert.Single(progress.StartedVideoBlocks);
        Assert.Throws<InvalidDataException>(() => SeasonValidator.ValidateDay(new DayDefinition([
            new SpotifyDefinition("song", null, "Song", "https://open.spotify.com/track/0Lr4kGOYn9l83EjuK6cZFQ"),
            new RevealDefinition("reward", "song", "Surprise")
        ])));
    }
}
