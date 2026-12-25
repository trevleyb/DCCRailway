using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary><c>POST /api/import/{format}</c> answers a proposal and changes nothing; <c>GET /api/config/export</c> zips the folder.</summary>
[TestFixture]
public class ImportEndpointTests {
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static ByteArrayContent Body(byte[] bytes) {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    private static Task<HttpResponseMessage> Import(HttpClient http, string format, byte[] bytes, string? connection = "sim") =>
        http.PostAsync($"/api/import/{format}{(connection is null ? "" : $"?connection={connection}")}", Body(bytes));

    private static async Task<ImportProposal> Proposal(HttpResponseMessage response) {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
        return JsonSerializer.Deserialize<ImportProposal>(text, ApiJson.Options)!;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    [Test]
    public async Task A_dccpanelcontroller_file_answers_its_proposal() {
        await using var server = await ServerFixture.StartAsync();
        var p = await Proposal(await Import(server.Http, "dcc-panel", File.ReadAllBytes(Fixture("ChelseaAndBalmain.json"))));
        Assert.That((p.Format, p.Items.Count, p.Skipped.Count), Is.EqualTo(("dcc-panel", 208, 140)));
    }

    [Test]
    public async Task A_jmri_panel_answers_its_proposal() {
        await using var server = await ServerFixture.StartAsync();
        var p = await Proposal(await Import(server.Http, "jmri-panel", File.ReadAllBytes(Fixture("jmri-panel.xml"))));
        Assert.That(p.Format, Is.EqualTo("jmri-panel"));
        Assert.That(p.Items, Has.Count.GreaterThan(200));
    }

    [Test]
    public async Task A_jmri_panel_zipped_with_an_appearance_file_takes_its_aspects() {
        await using var server = await ServerFixture.StartAsync();
        using var buffer = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, true)) {
            using (var s = zip.CreateEntry("panel.xml").Open()) s.Write(File.ReadAllBytes(Fixture("jmri-panel.xml")));
            using var w = new StreamWriter(zip.CreateEntry("appearance-dwarf.xml").Open());
            w.Write("<appearancetable><name>Made up</name><appearances><appearance><aspectname>Stop</aspectname><show>red</show></appearance>"
                    + "<appearance><aspectname>Shunt</aspectname><show>flashred</show></appearance></appearances></appearancetable>");
        }
        var p = await Proposal(await Import(server.Http, "jmri-panel", buffer.ToArray()));
        var system = p.Items.Single(i => i.Id == "chelsea-and-balmain-dwarf").Item;
        Assert.That(system.GetProperty("aspects").EnumerateObject().Select(a => a.Name), Is.EqualTo(new[] { "Stop", "Shunt" }));
    }

    [Test]
    public async Task A_full_size_file_with_its_panel_pictures_is_accepted() {
        await using var server = await ServerFixture.StartAsync();
        var doc = JsonNode.Parse(File.ReadAllText(Fixture("ChelseaAndBalmain.json")))!;
        var picture = Convert.ToBase64String(new byte[512 * 1024]); // about 700 kB of base64 per panel, over 4 MB in all
        foreach (var panel in doc["Panels"]!.AsArray()) panel!["Base64Image"] = picture;
        var bytes = Encoding.UTF8.GetBytes(doc.ToJsonString());
        Assert.That(bytes.Length, Is.GreaterThan(3 * 1024 * 1024));

        var p = await Proposal(await Import(server.Http, "dcc-panel", bytes));
        Assert.That(p.Items, Has.Count.EqualTo(208));
    }

    [Test]
    public async Task A_jmri_roster_answers_its_proposal() {
        await using var server = await ServerFixture.StartAsync();
        var p = await Proposal(await Import(server.Http, "jmri-roster", File.ReadAllBytes(Fixture("jmri-roster.xml")), null));
        Assert.That((p.Format, p.Items.Count), Is.EqualTo(("jmri-roster", 4))); // the address-0 loco is imported too (2026-12-26)
    }

    [TestCase("dcc-panel", "jmri-roster.xml", "not a DCCPanelController file")]
    [TestCase("jmri-panel", "jmri-roster.xml", "not a JMRI panel file")]
    [TestCase("jmri-roster", "ChelseaAndBalmain.json", "not a JMRI roster")]
    [TestCase("dcc-panel", null, "not a DCCPanelController file")]
    public async Task The_wrong_file_is_400_naming_the_format(string format, string? file, string start) {
        await using var server = await ServerFixture.StartAsync();
        var reply = await Import(server.Http, format, file is null ? [] : File.ReadAllBytes(Fixture(file)));
        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorAsync(reply), Does.StartWith(start));
    }

    [Test]
    public async Task An_unknown_format_is_404_naming_the_formats() {
        await using var server = await ServerFixture.StartAsync();
        var reply = await Import(server.Http, "itrain", [1, 2, 3]);
        Assert.That((reply.StatusCode, await ErrorAsync(reply)),
            Is.EqualTo((HttpStatusCode.NotFound, "unknown import format 'itrain': use dcc-panel or jmri-roster or jmri-panel")));
    }

    [Test]
    public async Task An_unknown_connection_is_400() {
        await using var server = await ServerFixture.StartAsync();
        var reply = await Import(server.Http, "dcc-panel", File.ReadAllBytes(Fixture("ChelseaAndBalmain.json")), "nope");
        Assert.That((reply.StatusCode, await ErrorAsync(reply)), Is.EqualTo((HttpStatusCode.BadRequest, "unknown connection 'nope'")));
    }

    [Test]
    public async Task A_proposal_changes_nothing_until_the_batch_is_posted() {
        await using var server = await ServerFixture.StartAsync();
        var version = server.Store.Version;
        var turnouts = File.ReadAllText(Path.Combine(server.Folder, "turnouts.json"));

        var p = await Proposal(await Import(server.Http, "dcc-panel", File.ReadAllBytes(Fixture("ChelseaAndBalmain.json"))));
        Assert.That(server.Store.Version, Is.EqualTo(version));
        Assert.That(File.ReadAllText(Path.Combine(server.Folder, "turnouts.json")), Is.EqualTo(turnouts));

        var edits = JsonSerializer.Serialize(p.Items.Select(i => i.Edit()).ToList(), ApiJson.Options);
        var applied = await server.Http.PostAsync("/api/config/edits", new StringContent(edits, Encoding.UTF8, "application/json"));
        Assert.That(applied.StatusCode, Is.EqualTo(HttpStatusCode.OK), await applied.Content.ReadAsStringAsync());
        Assert.That(server.Store.Config.Turnouts.Select(t => t.Id), Does.Contain("NT132"));
    }

    [Test]
    public async Task Export_is_the_config_folder_as_a_zip() {
        await using var server = await ServerFixture.StartAsync();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var image = new ByteArrayContent(png);
        image.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        Assert.That((await server.Http.PutAsync("/api/locos/gp9/image", image)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        File.WriteAllText(Path.Combine(server.Folder, ".commit"), "{}"); // a writer's leftovers are not part of the layout
        File.WriteAllText(Path.Combine(server.Folder, "turnouts.json.tmp-0123456789abcdef0123456789abcdef"), "{}");

        var reply = await server.Http.GetAsync("/api/config/export");
        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(reply.Content.Headers.ContentType!.MediaType, Is.EqualTo("application/zip"));
        Assert.That(reply.Content.Headers.ContentDisposition!.FileName?.Trim('"'), Does.Match(@"^layout-\d{8}-\d{4}\.zip$"));

        using var zip = new ZipArchive(new MemoryStream(await reply.Content.ReadAsByteArrayAsync()));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        var picture = server.Store.Config.Locos.Single(l => l.Id == "gp9").Image!;
        Assert.That(names, Does.Contain("railway.json").And.Contain("turnouts.json").And.Contain(picture));
        Assert.That(names, Has.None.EqualTo(".commit").And.None.Contains(".tmp-"));
        foreach (var entry in zip.Entries) {
            using var read = new MemoryStream();
            entry.Open().CopyTo(read);
            Assert.That(read.ToArray(), Is.EqualTo(File.ReadAllBytes(Path.Combine(server.Folder, entry.FullName))), entry.FullName);
        }
    }

    [Test]
    public async Task The_throttle_port_refuses_import_and_export() {
        await using var server = await ServerFixture.StartAsync(throttle: true);
        var import = await Import(server.Throttle!, "dcc-panel", File.ReadAllBytes(Fixture("ChelseaAndBalmain.json")));
        var export = await server.Throttle!.GetAsync("/api/config/export");
        Assert.That((import.StatusCode, export.StatusCode), Is.EqualTo((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)));
    }

    [Test]
    public async Task Both_routes_are_in_the_openapi_document() {
        await using var server = await ServerFixture.StartAsync();
        var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;
        Assert.That(doc["paths"]!["/api/import/{format}"]?["post"], Is.Not.Null);
        Assert.That(doc["paths"]!["/api/config/export"]?["get"]?["responses"]?["200"]?["content"]?["application/zip"], Is.Not.Null);
        Assert.That(doc["components"]!["schemas"]!["ImportProposal"], Is.Not.Null);
    }
}
