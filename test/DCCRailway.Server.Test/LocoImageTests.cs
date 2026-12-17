using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

/// <summary><c>PUT</c> and <c>DELETE /api/locos/{id}/image</c>: a picture is written under the layout folder and set by a checked edit.</summary>
[TestFixture]
public class LocoImageTests {
    // A 1×1 PNG.
    private static readonly byte[] Png1x1 = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static byte[] OtherPng(byte tag) => [.. Png1x1, tag]; // trailing bytes: still a distinct file

    private static async Task<HttpResponseMessage> PutImage(ServerFixture server, string id, byte[] bytes, string contentType) {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await server.Http.PutAsync($"/api/locos/{Uri.EscapeDataString(id)}/image", content);
    }

    private static async Task<LocoImageReply> Reply(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<LocoImageReply>(await response.Content.ReadAsStringAsync(), ApiJson.Options)!;

    private static string[] PictureFiles(ServerFixture server) {
        var folder = Path.Combine(server.Folder, "images", "locos");
        return Directory.Exists(folder) ? Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToArray()! : [];
    }

    private static string? ImageOf(ServerFixture server, string id) => server.Store.Config.Locos.Single(l => l.Id == id).Image;

    [Test]
    public async Task A_png_is_written_under_images_locos_and_set_on_the_loco() {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "gp9", Png1x1, "image/png");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var image = (await Reply(response)).Image!;
        Assert.That(image, Does.Match(@"^images/locos/gp9-[0-9a-f]{8}\.png$"));
        Assert.That(File.Exists(Path.Combine(server.Folder, image)));
        Assert.That(ImageOf(server, "gp9"), Is.EqualTo(image));
        Assert.That(File.ReadAllText(Path.Combine(server.Folder, "locos.json")), Does.Contain(image));
        Assert.That(await (await server.Http.GetAsync("/api/locos/gp9/image")).Content.ReadAsByteArrayAsync(), Is.EqualTo(Png1x1));
    }

    [Test]
    public async Task A_new_picture_replaces_the_old_file_unless_another_loco_uses_it() {
        await using var server = await ServerFixture.StartAsync();

        var a = (await Reply(await PutImage(server, "gp9", OtherPng(1), "image/png"))).Image!;
        var b = (await Reply(await PutImage(server, "gp9", OtherPng(2), "image/png"))).Image!;
        Assert.That(PictureFiles(server), Is.EqualTo(new[] { Path.GetFileName(b) }), "A's file is deleted");

        var switcher = server.Store.Config.Locos.Single(l => l.Id == "switcher") with { Image = b };
        var shared = await server.Store.EditAsync([new ConfigEdit.Update(ConfigKind.Locos, "switcher", JsonSerializer.SerializeToElement(switcher, ApiJson.Options))], default);
        Assert.That(shared.Applied, Is.True, string.Join("; ", shared.Errors));

        var c = (await Reply(await PutImage(server, "gp9", OtherPng(3), "image/png"))).Image!;
        Assert.That(PictureFiles(server), Is.EquivalentTo(new[] { Path.GetFileName(b), Path.GetFileName(c) }), "B is still the switcher's");
        Assert.That(a, Is.Not.EqualTo(b));
    }

    [Test]
    public async Task The_same_picture_twice_keeps_the_file() {
        await using var server = await ServerFixture.StartAsync();

        var first = (await Reply(await PutImage(server, "gp9", Png1x1, "image/png"))).Image!;
        var second = await PutImage(server, "gp9", Png1x1, "image/png");

        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK), await second.Content.ReadAsStringAsync());
        Assert.That((await Reply(second)).Image, Is.EqualTo(first));
        Assert.That(File.Exists(Path.Combine(server.Folder, first)));
    }

    [Test]
    public async Task Too_big_is_413_and_leaves_nothing() {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "gp9", new byte[5 * 1024 * 1024 + 1], "image/png");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("a picture must be 5 MB or less"));
        Assert.That(PictureFiles(server), Is.Empty);
        Assert.That(ImageOf(server, "gp9"), Is.Null);
    }

    [Test]
    public async Task Not_an_image_type_is_415() {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "gp9", Encoding.UTF8.GetBytes("hello"), "text/plain");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("a picture must be PNG, JPEG, GIF or WebP"));
        Assert.That(PictureFiles(server), Is.Empty);
    }

    [TestCase("image/jpeg", ".jpg")]
    [TestCase("image/gif", ".gif")]
    [TestCase("image/webp", ".webp")]
    [TestCase("IMAGE/PNG; charset=binary", ".png")]
    public async Task Each_kind_of_picture_gets_its_extension(string contentType, string extension) {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "gp9", Png1x1, contentType);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That((await Reply(response)).Image, Does.EndWith(extension));
    }

    [Test]
    public async Task An_unknown_loco_is_404_and_leaves_nothing() {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "nope", Png1x1, "image/png");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(PictureFiles(server), Is.Empty);
    }

    [Test]
    public async Task A_refused_edit_deletes_the_file_it_wrote() {
        await using var server = await ServerFixture.StartAsync();
        var locos = Path.Combine(server.Folder, "locos.json");
        File.WriteAllText(locos, File.ReadAllText(locos) + "\n// changed by hand\n");

        var response = await PutImage(server, "gp9", Png1x1, "image/png");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await response.Content.ReadAsStringAsync());
        Assert.That(PictureFiles(server), Is.Empty);
        Assert.That(ImageOf(server, "gp9"), Is.Null);
    }

    [Test]
    public async Task Removing_clears_the_image_and_deletes_an_unshared_file() {
        await using var server = await ServerFixture.StartAsync();
        await PutImage(server, "gp9", Png1x1, "image/png");

        var response = await server.Http.DeleteAsync("/api/locos/gp9/image");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(await Reply(response), Is.EqualTo(new LocoImageReply("gp9", null)));
        Assert.That(ImageOf(server, "gp9"), Is.Null);
        Assert.That(PictureFiles(server), Is.Empty);
    }

    [Test]
    public async Task Removing_from_an_unknown_loco_is_404() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await server.Http.DeleteAsync("/api/locos/nope/image")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task A_safe_file_name_is_made_from_an_id_with_spaces_and_punctuation() {
        await using var server = await ServerFixture.StartAsync();
        var added = await server.Http.PostAsync("/api/locos", new StringContent("""{"id":"a b+c","address":7,"connection":"sim"}""", Encoding.UTF8, "application/json"));
        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.Created), await added.Content.ReadAsStringAsync());

        var response = await PutImage(server, "a b+c", Png1x1, "image/png");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That((await Reply(response)).Image, Does.Match(@"^images/locos/a_b_c-[0-9a-f]{8}\.png$"));
    }

    [Test]
    public async Task Uploading_needs_the_token_when_one_is_set() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        Assert.That((await PutImage(server, "gp9", Png1x1, "image/png")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
