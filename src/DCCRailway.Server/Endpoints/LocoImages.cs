using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// A loco's picture: written as <c>images/locos/&lt;safe-id&gt;-&lt;8 hex of its SHA-256&gt;.&lt;ext&gt;</c> in the layout folder, then set
/// on the loco by a checked edit (<see cref="ConfigStore.EditAsync"/>). A refused edit deletes the file the call wrote; an applied
/// one deletes the picture it replaced when it is under <c>images/locos/</c> and no loco names it any more. A file of the same
/// name already there has the same content, so it is kept as it is.
/// </summary>
internal static class LocoImages {
    public const int MaxBytes = 5 * 1024 * 1024;
    public const string Folder = "images/locos/";
    public const string TooBig = "a picture must be 5 MB or less";
    public const string WrongType = "a picture must be PNG, JPEG, GIF or WebP";

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase) {
        ["image/png"] = ".png", ["image/jpeg"] = ".jpg", ["image/gif"] = ".gif", ["image/webp"] = ".webp",
    };

    public static async Task<IResult> PutAsync(ConfigStore store, string id, string? contentType, Stream body, CancellationToken ct) {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var media) || !Extensions.TryGetValue(media.MediaType.ToString(), out var extension)) {
            return ApiResults.Problem(StatusCodes.Status415UnsupportedMediaType, WrongType);
        }
        var bytes = await ReadAtMostAsync(body, MaxBytes + 1, ct);
        if (bytes.Length > MaxBytes) return ApiResults.Problem(StatusCodes.Status413PayloadTooLarge, TooBig);
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        if (store.ReadOnly) return ApiResults.Refusal(EditResult.Refused([ConfigStore.SingleFileRefusal]));

        var config = store.Config;
        var loco = Find(config, id);
        if (loco is null) return ApiResults.NotFound(ConfigKind.Locos, id);

        var relative = $"{Folder}{SafeId(id)}-{Convert.ToHexStringLower(SHA256.HashData(bytes))[..8]}{extension}";
        var full = FullPath(config.BaseDirectory, relative);
        var wrote = false;
        if (!File.Exists(full)) {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, bytes, ct);
            wrote = true;
        }

        try {
            var (result, previous) = await SetImageAsync(store, id, relative, ct);
            if (!result.Applied) return ApiResults.Refusal(result);
            DeleteIfUnused(store.Config, previous, relative);
            return ApiResults.Json(StatusCodes.Status200OK, new LocoImageReply(loco.Id, relative));
        } finally {
            // Whatever happened (a refusal, an exception), a file this call wrote stays only if a loco now names it.
            if (wrote && !Names(store.Config, relative)) TryDelete(full);
        }
    }

    public static async Task<IResult> RemoveAsync(ConfigStore store, string id, CancellationToken ct) {
        if (ApiResults.WhileRestarting(store) is { } busy) return busy;
        var loco = Find(store.Config, id);
        if (loco is null) return ApiResults.NotFound(ConfigKind.Locos, id);

        var (result, previous) = await SetImageAsync(store, id, null, ct);
        if (!result.Applied) return ApiResults.Refusal(result);
        DeleteIfUnused(store.Config, previous, null);
        return ApiResults.Json(StatusCodes.Status200OK, new LocoImageReply(loco.Id, null));
    }

    /// <summary>
    /// Sets only the loco's <c>image</c>, on the loco as it is once the store is held, so a change made to it meanwhile (its
    /// name, its tags) is kept. Also gives the picture it had then, for <see cref="DeleteIfUnused"/>.
    /// </summary>
    private static async Task<(EditResult Result, string? Previous)> SetImageAsync(ConfigStore store, string id, string? image, CancellationToken ct) {
        string? previous = null;
        var result = await store.EditAsync(c => {
            var now = Find(c, id) ?? throw new ConfigEditException($"no {ApiJson.KindPath(ConfigKind.Locos)} item '{id}'", EditFailure.NotFound,
                                                                    ApiJson.KindPath(ConfigKind.Locos), id);
            previous = now.Image;
            return [Update(now with { Image = image })];
        }, ct);
        return (result, previous);
    }

    /// <summary>The id with every character outside <c>A-Z a-z 0-9 - _</c> replaced by <c>_</c>.</summary>
    internal static string SafeId(string id) {
        var text = new StringBuilder(id.Length);
        foreach (var c in id) text.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        return text.ToString();
    }

    private static LocoConfig? Find(RailwayConfig config, string id) => config.Locos.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.Ordinal));

    private static ConfigEdit Update(LocoConfig loco) =>
        new ConfigEdit.Update(ConfigKind.Locos, loco.Id, JsonSerializer.SerializeToElement(loco, ApiJson.Options));

    private static bool Names(RailwayConfig config, string relative) =>
        config.Locos.Any(l => l.Image is { } image && string.Equals(Normalise(image), relative, StringComparison.Ordinal));

    private static string Normalise(string path) => path.Replace('\\', '/');

    private static string FullPath(string baseDirectory, string relative) => Path.GetFullPath(Path.Combine(baseDirectory, relative));

    /// <summary>Deletes <paramref name="previous"/> when it is a picture file of ours (under <see cref="Folder"/>), is not <paramref name="now"/>, and no loco names it.</summary>
    private static void DeleteIfUnused(RailwayConfig config, string? previous, string? now) {
        if (previous is not { Length: > 0 }) return;
        var relative = Normalise(previous);
        if (!relative.StartsWith(Folder, StringComparison.Ordinal) || relative == now || Names(config, relative)) return;
        var root = Path.GetFullPath(config.BaseDirectory);
        var full = FullPath(root, relative);
        if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return;
        TryDelete(full);
    }

    private static void TryDelete(string full) {
        try {
            File.Delete(full);
        } catch (IOException) {
            // a leftover picture file is harmless
        } catch (UnauthorizedAccessException) {
        }
    }

    private static async Task<byte[]> ReadAtMostAsync(Stream body, int limit, CancellationToken ct) {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (buffer.Length < limit) {
            var read = await body.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, limit - buffer.Length)), ct);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
