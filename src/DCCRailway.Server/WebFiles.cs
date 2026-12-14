using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace DCCRailway.Server;

/// <summary>
/// How the web app's files are served from a plain folder. Publishing leaves a <c>.br</c> and a <c>.gz</c> copy beside most files;
/// the copy the browser takes (brotli first, then gzip) is served in place of the file, with the file's own Content-Type. .NET's
/// built-in support for these copies (<c>MapStaticAssets</c>) works only from the build's static-web-assets manifest, which a plain
/// <c>wwwroot</c> or a <c>--web-root</c> folder does not have, so the choice is made here and <c>UseStaticFiles</c> serves the copy.
/// Fingerprinted <c>_framework</c> files never change, so they are cached for good; everything else is revalidated each time.
/// </summary>
public static partial class WebFiles {
    private const string ChosenKey = "dcc-web-original";
    private const string Immutable = "public, max-age=31536000, immutable";

    /// <summary>The encodings tried, best first, with the extension of their copies.</summary>
    private static readonly (string Encoding, string Extension)[] Copies = [("br", ".br"), ("gzip", ".gz")];

    /// <summary>The default content types plus Blazor's (<c>.dat</c>, <c>.blat</c> and <c>.br</c> are unknown to it).</summary>
    public static FileExtensionContentTypeProvider ContentTypes() {
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = "application/octet-stream";
        types.Mappings[".blat"] = "application/octet-stream";
        types.Mappings[".br"] = "application/octet-stream";
        return types;
    }

    /// <summary>
    /// The file to send for <paramref name="path"/>: its compressed copy if one exists and the request takes that encoding
    /// (with the encoding), else the file itself (encoding null). Null when the file itself does not exist.
    /// </summary>
    public static (IFileInfo File, string? Encoding)? Choose(HttpRequest request, IFileProvider files, string path) {
        var original = files.GetFileInfo(path);
        if (!original.Exists || original.IsDirectory) return null;
        var accepted = request.Headers.AcceptEncoding;
        foreach (var (encoding, extension) in Copies) {
            if (!Takes(accepted, encoding)) continue;
            var copy = files.GetFileInfo(path + extension);
            if (copy.Exists && !copy.IsDirectory) return (copy, encoding);
        }
        return (original, null);
    }

    /// <summary>Whether any compressed copy of <paramref name="path"/> exists (its reply then varies by Accept-Encoding).</summary>
    private static bool HasCopy(IFileProvider files, string path) => Copies.Any(c => files.GetFileInfo(path + c.Extension).Exists);

    /// <summary>
    /// Whether an Accept-Encoding header takes <paramref name="encoding"/>: named with a quality above zero, or not named and
    /// <c>*</c> is there with a quality above zero.
    /// </summary>
    private static bool Takes(StringValues header, string encoding) {
        if (!StringWithQualityHeaderValue.TryParseList(header, out var values)) return false;
        double? named = null, any = null;
        foreach (var value in values) {
            var quality = value.Quality ?? 1;
            if (StringSegment.Equals(value.Value, encoding, StringComparison.OrdinalIgnoreCase)) named = quality;
            else if (value.Value == "*") any = quality;
        }
        return (named ?? any ?? 0) > 0;
    }

    /// <summary>
    /// Middleware before <c>UseStaticFiles</c>: a GET or HEAD for a file that has a copy the request takes is pointed at the copy,
    /// and the original path is kept for <see cref="PrepareResponse"/>.
    /// </summary>
    public static RequestDelegate PickCopy(RequestDelegate next, IFileProvider files) => context => {
        var request = context.Request;
        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && request.Path.HasValue
            && Choose(request, files, request.Path.Value!) is { Encoding: { } encoding } chosen) {
            context.Items[ChosenKey] = (request.Path.Value!, encoding);
            request.Path = request.Path.Value + Copies.First(c => c.Encoding == encoding).Extension;
        }
        return next(context);
    };

    /// <summary>
    /// <c>StaticFileOptions.OnPrepareResponse</c>: a copy gets the original's Content-Type and its Content-Encoding; any file with
    /// copies says it varies by Accept-Encoding; caching as the class says.
    /// </summary>
    public static Action<StaticFileResponseContext> PrepareResponse(IFileProvider files, IContentTypeProvider types) => file => {
        var context = file.Context;
        var path = context.Request.Path.Value!;
        if (context.Items[ChosenKey] is (string original, string encoding)) {
            path = original;
            if (types.TryGetContentType(original, out var type)) context.Response.ContentType = type;
            context.Response.Headers.ContentEncoding = encoding;
        }
        if (HasCopy(files, path)) context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
        context.Response.Headers.CacheControl = IsFingerprinted(path) ? Immutable : "no-cache";
    };

    /// <summary>Sends index.html (its compressed copy if the request takes one), never cached: the SPA fallback.</summary>
    public static async Task SendIndexAsync(HttpContext context, IFileProvider files) {
        if (Choose(context.Request, files, "/index.html") is not var (file, encoding)) return;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache";
        if (HasCopy(files, "/index.html")) context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
        if (encoding is not null) context.Response.Headers.ContentEncoding = encoding;
        context.Response.ContentLength = file.Length;
        await context.Response.SendFileAsync(file, context.RequestAborted);
    }

    /// <summary>The extensions of web assets: a missing one is a 404, not the app. Anything else is a page address.</summary>
    private static readonly HashSet<string> AssetExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".js", ".mjs", ".css", ".wasm", ".dll", ".pdb", ".dat", ".blat", ".webcil", ".json", ".map", ".ico", ".png", ".jpg", ".jpeg",
        ".gif", ".svg", ".webp", ".woff", ".woff2", ".ttf", ".otf", ".txt", ".br", ".gz", ".html", ".webmanifest"
    };

    /// <summary>
    /// Whether a request that matched nothing is for a missing asset rather than a page of the app: anything under /_framework/ or
    /// /_content/, or a last segment whose extension is one of <see cref="AssetExtensions"/>. A page address with a dot, such as
    /// /locos/GP38.2 or /turnouts/GP38.323 (<c>.323</c> has a content type, but is no web asset), is not one.
    /// </summary>
    public static bool IsAsset(PathString path) =>
        path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase)
        || AssetExtensions.Contains(Path.GetExtension(path.Value ?? ""));

    /// <summary>A file under /_framework/ whose name carries the build's fingerprint (<c>name.0123456789.ext</c>).</summary>
    private static bool IsFingerprinted(string path) =>
        path.StartsWith("/_framework/", StringComparison.OrdinalIgnoreCase) && Fingerprint().IsMatch(path);

    [GeneratedRegex(@"\.[a-z0-9]{10}\.[a-z0-9]+$")]
    private static partial Regex Fingerprint();
}
