using System.Text.RegularExpressions;

namespace DayDropCal.Core;

public sealed record EmbeddedMediaLink(string Provider, string Url, string? EmbedUrl);

// Accept sharing links, never arbitrary iframe HTML or user-controlled embed hosts.
public static partial class EmbeddedMedia
{
    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")] private static partial Regex YouTubeId();
    [GeneratedRegex("^[0-9]{1,12}$")] private static partial Regex VimeoId();
    [GeneratedRegex("^[A-Za-z0-9]{1,64}$")] private static partial Regex VimeoHash();
    [GeneratedRegex("^[A-Za-z0-9]{22}$")] private static partial Regex SpotifyId();

    public static EmbeddedMediaLink? Video(string? value)
    {
        if (!Https(value, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? id = null;
        if (host == "youtu.be" && parts.Length == 1) id = parts[0];
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "www.youtube-nocookie.com" or "youtube-nocookie.com")
        {
            if (parts is ["watch"]) id = Query(uri, "v");
            else if (parts.Length == 2 && parts[0] is "embed" or "shorts" or "live") id = parts[1];
        }
        if (id is not null && YouTubeId().IsMatch(id))
            return new("YouTube", $"https://www.youtube.com/watch?v={id}", $"https://www.youtube-nocookie.com/embed/{id}");

        if (host is not ("vimeo.com" or "www.vimeo.com" or "player.vimeo.com"))
        {
            // Direct files use the browser's native video player. The URL is
            // never fetched by our server, and only HTTPS media loads on demand.
            if (new[] { ".mp4", ".webm", ".mov", ".ogv", ".ogg" }.Any(ext => uri.AbsolutePath.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                return new("Video file", uri.AbsoluteUri, null);
            return null;
        }
        string? hash = null;
        if (host == "player.vimeo.com" && parts is ["video", var video])
        {
            id = video; hash = Query(uri, "h");
        }
        else if (host != "player.vimeo.com" && parts.Length is 1 or 2)
        {
            id = parts[0]; hash = parts.Length == 2 ? parts[1] : Query(uri, "h");
        }
        else return null;
        if (id is null || !VimeoId().IsMatch(id) || hash is not null && !VimeoHash().IsMatch(hash)) return null;
        return new("Vimeo", $"https://vimeo.com/{id}" + (hash is null ? "" : "/" + hash),
            $"https://player.vimeo.com/video/{id}" + (hash is null ? "" : "?h=" + hash));
    }

    public static EmbeddedMediaLink? Spotify(string? value)
    {
        if (!Https(value, out var uri) || uri.Host != "open.spotify.com") return null;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 && (parts[0] == "embed" || parts[0].StartsWith("intl-", StringComparison.Ordinal))) parts = parts[1..];
        if (parts is not ["track", var id] || !SpotifyId().IsMatch(id)) return null;
        return new("Spotify", $"https://open.spotify.com/track/{id}", $"https://open.spotify.com/embed/track/{id}");
    }

    private static bool Https(string? value, out Uri uri)
    {
        uri = null!;
        if (value is null or { Length: > 2000 } || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme != "https" || parsed.UserInfo.Length != 0 || !parsed.IsDefaultPort) return false;
        uri = parsed;
        return true;
    }
    private static string? Query(Uri uri, string key)
    {
        foreach (var item in uri.Query.TrimStart('?').Split('&'))
        {
            var pair = item.Split('=', 2);
            if (pair.Length == 2 && pair[0] == key) return Uri.UnescapeDataString(pair[1]);
        }
        return null;
    }
}
