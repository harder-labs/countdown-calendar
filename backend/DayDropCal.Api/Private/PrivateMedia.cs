using Azure.Storage.Blobs.Models;
using DayDropCal.Core;

namespace DayDropCal.Api.Private;

public sealed record StoredPhoto(byte[] Bytes, string ContentType);
public sealed class PrivateMedia(BlobDocuments blobs)
{
    public const int MaxUploadBytes = 5 * 1024 * 1024;
    public static bool AllowedContentType(string? contentType) => contentType is "image/jpeg" or "image/png" or "image/webp";

    public async Task<string> Upload(HttpRequest request, CancellationToken ct)
    {
        if (!AllowedContentType(request.ContentType)) throw new CalendarRuleException("Choose a JPEG, PNG or WebP photo.");
        if (request.ContentLength is <= 0 or > MaxUploadBytes) throw new CalendarRuleException("Photo must be at most 5 MB.");
        using var stream = new MemoryStream();
        var buffer = new byte[81920];
        for (int read; (read = await request.Body.ReadAsync(buffer, ct)) > 0;)
        {
            if (stream.Length + read > MaxUploadBytes) throw new CalendarRuleException("Photo must be at most 5 MB.");
            stream.Write(buffer, 0, read);
        }
        var bytes = stream.ToArray();
        if (bytes.Length > MaxUploadBytes || !MatchesImage(bytes, request.ContentType!)) throw new CalendarRuleException("Photo format does not match the uploaded file.");
        var id = Guid.NewGuid().ToString("N");
        await blobs.Container("media").GetBlobClient(id).UploadAsync(BinaryData.FromBytes(bytes), new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = request.ContentType },
            Conditions = new BlobRequestConditions { IfNoneMatch = Azure.ETag.All }
        }, ct);
        return id;
    }

    public async Task<bool> Exists(string id, CancellationToken ct) => SeasonValidator.ValidMediaId(id) &&
        (await blobs.Container("media").GetBlobClient(id).ExistsAsync(ct)).Value;

    public async Task<StoredPhoto?> Read(string id, CancellationToken ct)
    {
        if (!SeasonValidator.ValidMediaId(id)) return null;
        try
        {
            var response = (await blobs.Container("media").GetBlobClient(id).DownloadContentAsync(ct)).Value;
            var type = response.Details.ContentType;
            var bytes = response.Content.ToArray();
            return AllowedContentType(type) && bytes.Length <= MaxUploadBytes && MatchesImage(bytes, type)
                ? new(bytes, type) : null;
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404) { return null; }
    }

    // The dashboard re-encodes photos in the browser to strip metadata. The server admits only inert raster formats.
    private static bool MatchesImage(byte[] data, string type) => type switch
    {
        "image/jpeg" => data.Length >= 4 && data[0] == 0xff && data[1] == 0xd8 && data[2] == 0xff && data[^2] == 0xff && data[^1] == 0xd9,
        "image/png" => data.Length >= 24 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "image/webp" => data.Length >= 16 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8),
        _ => false
    };
}
