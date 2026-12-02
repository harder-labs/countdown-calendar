using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace DayDropCal.Api.Private;

public sealed record BlobDocument<T>(T Value, ETag ETag);
public sealed class StorageConflictException : Exception;

// One small adapter for all private JSON documents. Callbacks must be free of external side effects.
public sealed class BlobDocuments(BlobServiceClient service)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowOutOfOrderMetadataProperties = true,
        MaxDepth = 64
    };
    public BlobContainerClient Container(string name) => service.GetBlobContainerClient(name);

    public async Task<BlobDocument<T>?> Read<T>(string container, string key, CancellationToken ct = default, BlobDocument<T>? cached = null) where T : class
    {
        try
        {
            var client = Container(container).GetBlobClient(key);
            if (cached is not null && (await client.GetPropertiesAsync(cancellationToken: ct)).Value.ETag == cached.ETag)
                return cached;
            var response = (await client.DownloadContentAsync(ct)).Value;
            if (response.Content.ToMemory().Length > 4_000_000) throw new InvalidDataException("Private document is too large.");
            var value = response.Content.ToObjectFromJson<T>(Json) ?? throw new InvalidDataException("Invalid private document.");
            return new(value, response.Details.ETag);
        }
        catch (RequestFailedException ex) when (ex.Status == 404 && ex.ErrorCode == "BlobNotFound") { return null; }
    }

    public async Task<string?> Version(string container, string key, CancellationToken ct)
    {
        try { return (await Container(container).GetBlobClient(key).GetPropertiesAsync(cancellationToken: ct)).Value.ETag.ToString(); }
        catch (RequestFailedException ex) when (ex.Status == 404 && ex.ErrorCode == "BlobNotFound") { return null; }
    }

    public async Task<bool> Write<T>(string container, string key, T value, ETag? previous = null, CancellationToken ct = default) where T : class =>
        (await WriteVersion(container, key, value, previous, ct)) is not null;

    public async Task<ETag?> WriteVersion<T>(string container, string key, T value, ETag? previous = null, CancellationToken ct = default) where T : class
    {
        var data = BinaryData.FromObjectAsJson(value, Json);
        if (data.ToMemory().Length > 4_000_000) throw new InvalidDataException("Private document is too large.");
        try
        {
            var response = await Container(container).GetBlobClient(key).UploadAsync(data, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" },
                Conditions = previous is { } etag
                    ? new BlobRequestConditions { IfMatch = etag }
                    : new BlobRequestConditions { IfNoneMatch = ETag.All }
            }, ct);
            return response.Value.ETag;
        }
        catch (RequestFailedException ex) when (ex.Status == 412 || ex.Status == 409 && ex.ErrorCode == "BlobAlreadyExists") { return null; }
    }

    public async Task<TResult> Change<T, TResult>(string container, string key, Func<T?, (T? Document, TResult Result)> change, CancellationToken ct = default) where T : class
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var existing = await Read<T>(container, key, ct);
            var (value, result) = change(existing?.Value);
            if (value is null || await Write(container, key, value, existing?.ETag, ct)) return result;
            await Task.Delay(TimeSpan.FromMilliseconds(10 * (attempt + 1)), ct);
        }
        throw new StorageConflictException();
    }

    public async Task<IReadOnlyList<string>> Keys(string container, string prefix, CancellationToken ct = default)
    {
        var keys = new List<string>();
        await foreach (var blob in Container(container).GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, ct))
        {
            keys.Add(blob.Name);
            if (keys.Count > 500) throw new InvalidDataException("Private document list is too large.");
        }
        return keys;
    }
}
