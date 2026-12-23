using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DCCRailway.Service.Throttles;

namespace DCCRailway.Server.Test;

/// <summary>R7a: a throttle session drives with momentum and the brake: <c>POST /api/throttles/{session}/locos/{loco}/drive</c>.</summary>
[TestFixture]
public class ThrottleDriveTests {
    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Test]
    public async Task Driving_eases_on_the_server_and_says_what_it_took() {
        await using var server = await ServerFixture.StartAsync();
        var session = await ThrottleEndpointTests.OpenAsync(server.Http, "Cab");
        await ThrottleEndpointTests.TakeAsync(server.Http, session, "gp9");

        var drive = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/drive",
            Json("""{"speed":80,"direction":"fwd","momentum":5,"brake":"service"}"""));

        Assert.That(drive.StatusCode, Is.EqualTo(HttpStatusCode.OK), await drive.Content.ReadAsStringAsync());
        var body = JsonNode.Parse(await drive.Content.ReadAsStringAsync())!;
        Assert.That(((string?)body["loco"], (int?)body["speed"], (int?)body["momentum"], (string?)body["brake"]), Is.EqualTo(("gp9", (int?)80, (int?)5, "service")));
        Assert.That(server.Store.Service.Motion("gp9"), Is.EqualTo(new MotionState("gp9", 80, 5, BrakePosition.Service, server.Store.Service.Motion("gp9")!.Speed)));
    }

    [TestCase("""{"speed":80,"momentum":11,"brake":"release"}""", "momentum must be 0-10")]
    [TestCase("""{"speed":80,"momentum":2,"brake":"hard"}""", "brake must be release, minimum, service, full or emergency")]
    [TestCase("""{"speed":127,"momentum":2,"brake":"release"}""", "speed must be 0-126")]
    public async Task A_wrong_body_is_refused(string json, string says) {
        await using var server = await ServerFixture.StartAsync();
        var session = await ThrottleEndpointTests.OpenAsync(server.Http, "Cab");
        await ThrottleEndpointTests.TakeAsync(server.Http, session, "gp9");

        var drive = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/drive", Json(json));

        Assert.That(drive.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await drive.Content.ReadAsStringAsync(), Does.Contain(says));
    }

    [Test]
    public async Task Releasing_ends_the_ease() {
        await using var server = await ServerFixture.StartAsync();
        var session = await ThrottleEndpointTests.OpenAsync(server.Http, "Cab");
        await ThrottleEndpointTests.TakeAsync(server.Http, session, "gp9");
        await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/drive", Json("""{"speed":100,"momentum":5,"brake":"release"}"""));
        Assert.That(server.Store.Service.Motion("gp9"), Is.Not.Null);

        var released = await server.Http.DeleteAsync($"/api/throttles/{session}/locos/gp9");

        Assert.That(released.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(server.Store.Service.Motion("gp9"), Is.Null);
    }

    [Test]
    public async Task A_loco_not_held_is_refused_as_for_speed() {
        await using var server = await ServerFixture.StartAsync();
        var session = await ThrottleEndpointTests.OpenAsync(server.Http, "Cab");

        var drive = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/drive", Json("""{"speed":10,"momentum":1,"brake":"release"}"""));
        var speed = await server.Http.PostAsync($"/api/throttles/{session}/locos/gp9/speed", Json("""{"speed":10}"""));

        Assert.That(drive.StatusCode, Is.EqualTo(speed.StatusCode));
    }
}
