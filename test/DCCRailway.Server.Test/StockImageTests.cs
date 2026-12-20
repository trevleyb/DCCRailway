using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DCCRailway.Client;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

/// <summary><c>GET</c>, <c>PUT</c> and <c>DELETE /api/stock/{id}/image</c>: as for locos, under <c>images/stock/</c>.</summary>
[TestFixture]
public class StockImageTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly byte[] Png1x1 = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static byte[] OtherPng(byte tag) => [.. Png1x1, tag];

    private static async Task<HttpResponseMessage> PutImage(ServerFixture server, string id, byte[] bytes, string contentType = "image/png") {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await server.Http.PutAsync($"/api/stock/{Uri.EscapeDataString(id)}/image", content);
    }

    private static async Task<StockImageReply> Reply(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<StockImageReply>(await response.Content.ReadAsStringAsync(), ApiJson.Options)!;

    private static string[] PictureFiles(ServerFixture server) {
        var folder = Path.Combine(server.Folder, "images", "stock");
        return Directory.Exists(folder) ? Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToArray()! : [];
    }

    private static string? ImageOf(ServerFixture server, string id) => server.Store.Config.Stock.Single(s => s.Id == id).Image;

    [Test]
    public async Task A_png_is_written_under_images_stock_and_set_on_the_car() {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "bx-40123", Png1x1);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var reply = await Reply(response);
        Assert.Multiple(async () => {
            Assert.That(reply.Stock, Is.EqualTo("bx-40123"));
            Assert.That(reply.Image, Does.Match(@"^images/stock/bx-40123-[0-9a-f]{8}\.png$"));
            Assert.That(ImageOf(server, "bx-40123"), Is.EqualTo(reply.Image));
            Assert.That(File.ReadAllText(Path.Combine(server.Folder, "stock.json")), Does.Contain(reply.Image!));
            Assert.That(await (await server.Http.GetAsync("/api/stock/bx-40123/image")).Content.ReadAsByteArrayAsync(), Is.EqualTo(Png1x1));
        });
    }

    [Test]
    public async Task A_new_picture_replaces_the_old_file_unless_another_car_uses_it() {
        await using var server = await ServerFixture.StartAsync();
        var a = (await Reply(await PutImage(server, "bx-40123", OtherPng(1)))).Image!;
        var b = (await Reply(await PutImage(server, "bx-40123", OtherPng(2)))).Image!;
        Assert.That(PictureFiles(server), Is.EqualTo(new[] { Path.GetFileName(b) }), "A's file is deleted");

        var other = server.Store.Config.Stock.Single(s => s.Id == "bx-40517") with { Image = b };
        var shared = await server.Store.EditAsync([new ConfigEdit.Update(ConfigKind.Stock, "bx-40517", JsonSerializer.SerializeToElement(other, ApiJson.Options))], default);
        Assert.That(shared.Applied, Is.True, string.Join("; ", shared.Errors));

        var c = (await Reply(await PutImage(server, "bx-40123", OtherPng(3)))).Image!;
        Assert.That(PictureFiles(server), Is.EquivalentTo(new[] { Path.GetFileName(b), Path.GetFileName(c) }), "B is still the other car's");
        Assert.That(a, Is.Not.EqualTo(b));
    }

    [Test]
    public async Task An_unknown_car_is_404_and_leaves_nothing() {
        await using var server = await ServerFixture.StartAsync();

        var response = await PutImage(server, "nope", Png1x1);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(PictureFiles(server), Is.Empty);
        Assert.That((await server.Http.GetAsync("/api/stock/nope/image")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Not_an_image_type_is_415() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await PutImage(server, "bx-40123", Png1x1, "text/plain")).StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType));
    }

    [Test]
    public async Task Removing_clears_the_image_and_deletes_the_file() {
        await using var server = await ServerFixture.StartAsync();
        await PutImage(server, "bx-40123", Png1x1);

        var response = await server.Http.DeleteAsync("/api/stock/bx-40123/image");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That((await Reply(response)).Image, Is.Null);
        Assert.That(ImageOf(server, "bx-40123"), Is.Null);
        Assert.That(PictureFiles(server), Is.Empty);
    }

    [Test]
    public async Task A_loco_picture_named_by_stock_is_kept_when_the_loco_changes_picture() {
        await using var server = await ServerFixture.StartAsync();
        var content = new ByteArrayContent(OtherPng(7));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        var locoImage = JsonSerializer.Deserialize<LocoImageReply>(await (await server.Http.PutAsync("/api/locos/gp9/image", content)).Content.ReadAsStringAsync(), ApiJson.Options)!.Image!;
        var car = server.Store.Config.Stock.Single(s => s.Id == "bx-40517") with { Image = locoImage };
        Assert.That((await server.Store.EditAsync([new ConfigEdit.Update(ConfigKind.Stock, car.Id, JsonSerializer.SerializeToElement(car, ApiJson.Options))], default)).Applied);

        await server.Http.DeleteAsync("/api/locos/gp9/image");

        Assert.That(File.Exists(Path.Combine(server.Folder, locoImage)), "the car still names it");
    }

    [Test]
    public async Task The_client_sets_reads_and_removes_a_stock_picture() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        Assert.That(await client.StockImageAsync("bx-40123", CancellationToken.None), Is.Null);
        var set = await client.SetStockImageAsync("bx-40123", Png1x1, "image/png", CancellationToken.None);
        Assert.That(set.Image, Does.StartWith("images/stock/"));
        Assert.That(await client.StockImageAsync("bx-40123", CancellationToken.None), Is.EqualTo(Png1x1));
        Assert.That((await client.RemoveStockImageAsync("bx-40123", CancellationToken.None)).Image, Is.Null);
    }
}
