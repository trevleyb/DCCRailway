using System.Net;

namespace DCCRailway.Server.Test;

/// <summary>
/// The web app's files: the publish-time compressed copies are served when the browser takes them, fingerprinted framework files are
/// cached for good and index.html never is, and a missing asset is a 404 rather than the app.
/// </summary>
[TestFixture]
public class StaticFileTests {
    private string _web = null!;

    /// <summary>
    /// A temp web root: index.html, app.js and a fingerprinted framework file, each with .br and .gz copies whose bodies say which they
    /// are (the client does not decompress), plus plain.css with no copies.
    /// </summary>
    [SetUp]
    public void SetUp() {
        _web = Path.Combine(Path.GetTempPath(), "dcc-web-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_web, "_framework"));
        foreach (var name in new[] { "index.html", "app.js", "_framework/dotnet.abcdef1234.js" }) {
            File.WriteAllText(Path.Combine(_web, name), name.EndsWith(".html") ? "<html>app</html>" : "plain " + name);
            File.WriteAllText(Path.Combine(_web, name + ".br"), "brotli " + name);
            File.WriteAllText(Path.Combine(_web, name + ".gz"), "gzip " + name);
        }
        File.WriteAllText(Path.Combine(_web, "plain.css"), "body{}");
        File.WriteAllText(Path.Combine(_web, "_framework", "blazor.webassembly.js"), "boot");
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_web, true);

    private static async Task<HttpResponseMessage> Get(ServerFixture server, string path, string? acceptEncoding) {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (acceptEncoding is not null) request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        return await server.Http.SendAsync(request);
    }

    [TestCase("gzip, deflate, br", "brotli", "br")]
    [TestCase("br;q=0.5, gzip", "brotli", "br")]
    [TestCase("gzip", "gzip", "gzip")]
    [TestCase("br;q=0, gzip", "gzip", "gzip")]
    [TestCase("*", "brotli", "br")]
    public async Task A_compressed_copy_is_served_when_the_browser_takes_it(string acceptEncoding, string body, string encoding) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, "/app.js", acceptEncoding);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo(body + " app.js"));
        Assert.That(response.Content.Headers.ContentEncoding, Is.EqualTo(new[] { encoding }));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/javascript"));
        Assert.That(response.Headers.Vary, Does.Contain("Accept-Encoding"));
    }

    [TestCase(null)]
    [TestCase("identity")]
    [TestCase("br;q=0, gzip;q=0")]
    public async Task The_original_is_served_when_the_browser_takes_no_copy(string? acceptEncoding) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, "/app.js", acceptEncoding);
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("plain app.js"));
        Assert.That(response.Content.Headers.ContentEncoding, Is.Empty);
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/javascript"));
        Assert.That(response.Headers.Vary, Does.Contain("Accept-Encoding"));
    }

    [Test]
    public async Task A_file_with_no_copy_is_served_as_it_is() {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, "/plain.css", "gzip, br");
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("body{}"));
        Assert.That(response.Content.Headers.ContentEncoding, Is.Empty);
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/css"));
    }

    [TestCase("/")]
    [TestCase("/index.html")]
    [TestCase("/status")]
    public async Task Index_is_served_compressed_and_never_cached(string path) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, path, "gzip, br");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("brotli index.html"));
        Assert.That(response.Content.Headers.ContentEncoding, Is.EqualTo(new[] { "br" }));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
        Assert.That(response.Headers.Vary, Does.Contain("Accept-Encoding"));
        Assert.That(response.Headers.CacheControl?.NoCache, Is.True);
    }

    [Test]
    public async Task A_fingerprinted_framework_file_is_cached_for_good_and_others_are_not() {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var fingerprinted = await Get(server, "/_framework/dotnet.abcdef1234.js", "gzip");
        Assert.That(await fingerprinted.Content.ReadAsStringAsync(), Is.EqualTo("gzip _framework/dotnet.abcdef1234.js"));
        Assert.That(fingerprinted.Headers.CacheControl?.ToString(), Is.EqualTo("public, max-age=31536000, immutable"));
        var boot = await Get(server, "/_framework/blazor.webassembly.js", "gzip");
        Assert.That(boot.Headers.CacheControl?.NoCache, Is.True);
        Assert.That(boot.Headers.CacheControl?.MaxAge, Is.Null);
    }

    [TestCase("/favicon.ico")]
    [TestCase("/_content/Radzen.Blazor/missing.js")]
    [TestCase("/_content/Somewhere/page")]
    [TestCase("/images/missing.png")]
    [TestCase("/fonts/missing.woff2")]
    [TestCase("/missing.css")]
    public async Task A_missing_asset_is_404_not_the_app(string path) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, path, null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), path);
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Not.Contain("app"), path);
    }

    [TestCase("/locos/GP38.2")]
    [TestCase("/turnouts/t1")]
    [TestCase("/sign-in")]
    public async Task A_page_address_still_gets_the_app(string path) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, path, null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("<html>app</html>"), path);
    }

    [TestCase("/turnouts/GP38.323")] // .323 is in the content-type map
    [TestCase("/locos/4472.c")]
    [TestCase("/locos/GP38.2")]
    public async Task A_page_address_ending_in_an_unusual_extension_gets_the_app(string path) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var reply = await Get(server, path, null);
        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(reply.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
    }

    [TestCase("/missing.js")]
    [TestCase("/missing.css")]
    [TestCase("/favicon.ico")]
    [TestCase("/x/missing.woff2")]
    public async Task A_missing_web_asset_is_404(string path) {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        Assert.That((await Get(server, path, null)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task The_app_version_is_served_and_never_cached() {
        File.WriteAllText(Path.Combine(_web, "app-version.txt"), "3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        var response = await Get(server, "/app-version.txt", null);
        Assert.Multiple(async () => {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("3f2504e0-4f89-11d3-9a0c-0305e82c3301"));
            Assert.That(response.Headers.CacheControl?.NoCache, Is.True);
        });
    }

    [Test]
    public async Task A_missing_app_version_is_404() {
        await using var server = await ServerFixture.StartAsync(webRoot: _web);
        Assert.That((await Get(server, "/app-version.txt", null)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
