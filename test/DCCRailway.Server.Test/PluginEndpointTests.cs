using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Controller.Virtual.Api;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary>A plugin's own endpoints, under its route: the Simulator's pretend cab bus.</summary>
[TestFixture]
public class PluginEndpointTests {
    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK) {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(expected), text);
        return JsonSerializer.Deserialize<T>(text, ApiJson.Options)!;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response) {
        var error = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["errors"]![0]!;
        return error is JsonObject o ? (string)o["message"]! : (string)error!;
    }

    [Test]
    public async Task A_plugin_endpoint_answers_for_its_connection() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Read<SimulatorCabBusReply>(await server.Http.GetAsync("/api/connections/sim/simulator/cab-bus"));

        Assert.That(reply.Devices.Select(d => (d.Address, d.Kind)), Is.EqualTo(new[] {
            (2, "cab with a display"), (3, "computer interface"), (4, "cab without a display"), (8, "AIU")
        }));
        Assert.That(reply.Devices.Single(d => d.Address == 3).ThisComputer, Is.True);
        Assert.That(reply.Devices.Single(d => d.Address == 2).Loco, Is.EqualTo("3"));
    }

    [Test]
    public async Task An_unknown_or_other_plugins_connection_is_404() {
        await using var server = await ServerFixture.StartAsync();

        var unknown = await server.Http.GetAsync("/api/connections/nope/simulator/cab-bus");
        var otherRoute = await server.Http.GetAsync("/api/connections/sim/nce/cab-bus");

        Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ErrorAsync(unknown), Is.EqualTo("no connection 'nope'"));
        Assert.That(otherRoute.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "no plugin route nce on a simulator connection");
    }

    [Test]
    public async Task A_connection_not_connected_is_409_connect_first() {
        await using var server = await ServerFixture.StartAsync();
        (await server.Http.PostAsync("/api/sim/connections/simB/fault", new StringContent("""{"reason":"cable pulled"}""", Encoding.UTF8, "application/json")))
            .EnsureSuccessStatusCode();

        var reply = await server.Http.GetAsync("/api/connections/simB/simulator/cab-bus");

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorAsync(reply), Is.EqualTo("connect 'simB' first"));
    }

    [Test]
    public async Task The_unsaved_form_answers_without_a_connection() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Read<SimulatorCabBusReply>(await server.Http.PostAsync("/api/plugins/simulator/cab-bus",
            new StringContent("{}", Encoding.UTF8, "application/json")));

        Assert.That(reply.Devices, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task The_throttle_port_refuses_plugin_endpoints() {
        await using var server = await ServerFixture.StartAsync(throttle: true);

        var saved = await server.Throttle!.GetAsync("/api/connections/sim/simulator/cab-bus");
        var unsaved = await server.Throttle!.PostAsync("/api/plugins/simulator/cab-bus", new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.That((saved.StatusCode, unsaved.StatusCode), Is.EqualTo((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)));
    }
}
