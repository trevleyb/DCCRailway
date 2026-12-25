using System.Net;
using System.Text;
using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Server.Endpoints;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

/// <summary><c>GET /api/system/ports</c>, <c>GET /api/system/plugins</c> and <c>POST /api/connections/test</c>.</summary>
[TestFixture]
public class SystemEndpointTests {
    private static async Task<T> Json<T>(HttpResponseMessage response) {
        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
        return JsonSerializer.Deserialize<T>(text, ApiJson.Options)!;
    }

    private static Task<HttpResponseMessage> Test(ServerFixture server, string body) =>
        server.Http.PostAsync("/api/connections/test", new StringContent(body, Encoding.UTF8, "application/json"));

    [Test]
    public async Task Ports_come_from_the_seam_sorted() {
        await using var server = await ServerFixture.StartAsync();
        server.RequestSeams.PortNames = () => ["/dev/tty.b", "/dev/tty.a"];

        var reply = await Json<SerialPortsReply>(await server.Http.GetAsync("/api/system/ports"));

        Assert.That(reply.Ports, Is.EqualTo(new[] { "/dev/tty.a", "/dev/tty.b" }));
    }

    [Test] // Trevor, 2026-12-22: on a Mac the cu. name is the one to use
    public async Task Mac_call_up_ports_come_first() {
        await using var server = await ServerFixture.StartAsync();
        server.RequestSeams.PortNames = () => ["/dev/tty.b", "/dev/ttyUSB0", "/dev/cu.b", "/dev/tty.a", "/dev/cu.a"];

        var reply = await Json<SerialPortsReply>(await server.Http.GetAsync("/api/system/ports"));

        Assert.That(reply.Ports, Is.EqualTo(new[] { "/dev/cu.a", "/dev/cu.b", "/dev/tty.a", "/dev/tty.b", "/dev/ttyUSB0" }));
    }

    [Test]
    public async Task Plugins_list_nce_with_its_adapters_and_the_simulator_as_simulator() {
        await using var server = await ServerFixture.StartAsync();

        var plugins = (await Json<PluginsReply>(await server.Http.GetAsync("/api/system/plugins"))).Plugins;

        Assert.That(plugins.Select(p => p.Name), Is.Ordered.Using((IComparer<string>)StringComparer.OrdinalIgnoreCase));
        var cab = plugins.Single(p => p.Name == "NCEPowerCab");
        Assert.That(cab.Adapters, Is.EqualTo(new[] { "NCEUSBSerial", "NCESerial" }));
        Assert.That(cab.Services, Is.EquivalentTo(new[] { "power", "throttle", "turnout", "light", "signal", "sensor" }));
        var sim = plugins.Single(p => p.Name == "Simulator");
        Assert.That((sim.Simulator, sim.Aliases, sim.Adapters), Is.EqualTo((true, (IReadOnlyList<string>)new[] { "Virtual" }, (IReadOnlyList<string>)Array.Empty<string>())));
    }

    [Test]
    public async Task Plugins_list_dcc_ex_loconet_xpressnet_ecos_and_the_central_station() {
        await using var server = await ServerFixture.StartAsync();

        var plugins = (await Json<PluginsReply>(await server.Http.GetAsync("/api/system/plugins"))).Plugins;

        Assert.Multiple(() => {
            Assert.That(plugins.Single(p => p.Name == "DCCEX").Services, Is.EquivalentTo(new[] { "power", "throttle", "turnout", "light", "signal", "sensor", "programming" }));
            Assert.That(plugins.Single(p => p.Name == "DigitraxLocoNet").Aliases, Is.EqualTo(new[] { "LocoNet", "Digitrax" }));
            Assert.That(plugins.Single(p => p.Name == "LenzXpressNet").Services, Does.Not.Contain("signal"));
            Assert.That(plugins.Single(p => p.Name == "EsuECoS").Aliases, Is.EqualTo(new[] { "ECoS", "ESU" }));
            Assert.That(plugins.Single(p => p.Name == "MarklinCS").Aliases, Is.EqualTo(new[] { "CS2", "CS3", "Marklin" }));
            Assert.That(plugins.Where(p => p.Name is "DCCEX" or "DigitraxLocoNet" or "LenzXpressNet" or "EsuECoS" or "MarklinCS").SelectMany(p => p.Adapters), Is.Empty,
                "their own screens, not the generic adapter form");
        });
    }

    [Test]
    public async Task Testing_a_simulator_connects_and_says_how_long() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"Simulator"}"""));

        Assert.That(reply.Ok, Is.True, reply.Message);
        Assert.That(reply.Message, Does.Match(@"^Connected in \d+ ms$"));
        Assert.That(reply.Ms, Is.Not.Null);
    }

    [Test]
    public async Task A_port_the_railway_holds_is_not_opened_again_and_other_settings_on_it_are_not_tested() {
        await using var server = await HoldingTtyXAsync();
        var opened = 0;
        server.RequestSeams.ConnectionTest = (_, _) => { Interlocked.Increment(ref opened); return Task.CompletedTask; };

        var reply = await Json<ConnectionTestReply>(await Test(server,
            """{"id":"other","plugin":"NCEPowerCab","adapter":{"type":"NCEUSBSerial","port":"/dev/TTY.x"}}"""));

        Assert.That(opened, Is.Zero);
        Assert.That(reply.Ok, Is.False, "settings that are not the ones running were never tried");
        Assert.That(reply.Message, Is.EqualTo("Not tested: the port is in use by connection 'sim', which is connected"));
        Assert.That(reply.Ms, Is.Null);
    }

    [Test]
    public async Task An_old_style_nce_connection_with_aius_tested_as_it_runs_is_said_in_use() {
        await using var server = await ServerFixture.StartAsync();
        const string pc = """{"id":"pc","plugin":"NCEPowerCab","adapter":{"type":"NCEUSBSerial","port":"/dev/dcc-test-aiu"},"pollers":[{"type":"AIU","cab":8,"intervalMs":500}]}""";
        var added = await server.Http.PostAsync("/api/connections", new StringContent(pc, System.Text.Encoding.UTF8, "application/json"));
        Assert.That(added.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.Created), await added.Content.ReadAsStringAsync());

        var reply = await Json<ConnectionTestReply>(await Test(server, pc));

        Assert.That(reply.Message, Does.StartWith("In use by connection 'pc', which is "));
    }

    [Test]
    public async Task A_port_given_in_settings_is_said_held() {
        await using var server = await HoldingTtyXAsync();

        var reply = await Json<ConnectionTestReply>(await Test(server,
            """{"id":"other","plugin":"NCEPowerCab","settings":{"adapter":"NCEUSBSerial","port":"/dev/TTY.x"}}"""));

        Assert.That(reply.Message, Is.EqualTo("Not tested: the port is in use by connection 'sim', which is connected"));
    }

    [Test]
    public async Task The_running_connection_s_own_settings_on_its_port_are_said_to_work() {
        await using var server = await HoldingTtyXAsync();
        var opened = 0;
        server.RequestSeams.ConnectionTest = (_, _) => { Interlocked.Increment(ref opened); return Task.CompletedTask; };

        var reply = await Json<ConnectionTestReply>(await Test(server,
            """{"id":"SIM","plugin":"simulator","adapter":{"type":"Serial","port":"/dev/TTY.x"}}"""));

        Assert.That(opened, Is.Zero);
        Assert.That(reply.Ok, Is.True, reply.Message);
        Assert.That(reply.Message, Is.EqualTo("In use by connection 'sim', which is connected"));
    }

    [Test]
    public async Task The_running_connection_with_unsaved_changes_is_tested_as_it_runs_and_says_so() { // Trevor, 2026-12-22
        await using var server = await HoldingTtyXAsync();

        var reply = await Json<ConnectionTestReply>(await Test(server,
            """{"id":"sim","plugin":"Simulator","adapter":{"type":"Serial","port":"/dev/tty.X","baud":19200}}"""));

        Assert.That((reply.Ok, reply.AsRunning), Is.EqualTo((true, true)), reply.Message);
        Assert.That(reply.Message, Is.EqualTo("Tested as it runs, without your unsaved changes (save them to try them): in use by connection 'sim', which is connected"));
    }

    /// <summary>
    /// On a Mac a serial device has two names, /dev/tty.X and /dev/cu.X: they are one port, so a test of one while the railway
    /// holds the other opens nothing (it failed as "the port is not there", Trevor 2026-12-23).
    /// </summary>
    [Test]
    public async Task The_cu_name_of_a_held_tty_port_is_the_same_port() {
        await using var server = await HoldingTtyXAsync();
        var opened = 0;
        server.RequestSeams.ConnectionTest = (_, _) => { Interlocked.Increment(ref opened); return Task.CompletedTask; };

        var reply = await Json<ConnectionTestReply>(await Test(server,
            """{"id":"other","plugin":"NCEPowerCab","settings":{"adapter":"NCEUSBSerial","port":"/dev/cu.X"}}"""));

        Assert.That(opened, Is.Zero);
        Assert.That(reply.Message, Is.EqualTo("Not tested: the port is in use by connection 'sim', which is connected"));
    }

    [Test]
    public async Task The_running_connection_moved_from_its_tty_name_to_its_cu_name_is_tested_as_it_runs() {
        await using var server = await HoldingTtyXAsync();

        var reply = await Json<ConnectionTestReply>(await Test(server,
            """{"id":"sim","plugin":"Simulator","adapter":{"type":"Serial","port":"/dev/cu.X"}}"""));

        Assert.That((reply.Ok, reply.AsRunning), Is.EqualTo((true, true)), reply.Message);
        Assert.That(reply.Message, Does.StartWith("Tested as it runs, without your unsaved changes (save them to try them)"));
    }

    /// <summary>A server whose running connection sim holds the port /dev/tty.X.</summary>
    private static async Task<ServerFixture> HoldingTtyXAsync() {
        var server = await ServerFixture.StartAsync();
        var sim = server.Store.Config.Connections.Single(c => c.Id == "sim") with { Adapter = new AdapterConfig { Type = "Serial", Port = "/dev/tty.X" } };
        var edit = await server.Store.EditAsync([new ConfigEdit.Update(ConfigKind.Connections, "sim", JsonSerializer.SerializeToElement(sim, ApiJson.Options))], default);
        Assert.That(edit.Applied, Is.True, string.Join("; ", edit.Errors));
        return server;
    }

    [Test]
    public async Task An_unknown_plugin_says_so() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"Nope"}"""));

        Assert.That(reply.Ok, Is.False);
        Assert.That(reply.Message, Does.StartWith("Unknown plugin 'Nope'"));
    }

    [Test]
    public async Task A_bad_adapter_says_what_the_plugin_said() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"NCEPowerCab"}"""));

        Assert.That(reply.Ok, Is.False);
        Assert.That(reply.Message, Does.Contain("choose the port the NCE adapter is on"));
    }

    [Test]
    public async Task A_connect_that_fails_says_why() {
        await using var server = await ServerFixture.StartAsync();
        server.RequestSeams.ConnectionTest = (_, _) => throw new IOException("port busy");

        var reply = await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"Simulator"}"""));

        Assert.That((reply.Ok, reply.Message), Is.EqualTo((false, "Could not connect: port busy")));
    }

    [Test]
    public async Task A_connect_that_never_answers_stops_at_the_timeout() {
        await using var server = await ServerFixture.StartAsync();
        server.RequestSeams.ConnectionTestTimeout = TimeSpan.FromMilliseconds(200);
        server.RequestSeams.ConnectionTest = (_, ct) => Task.Delay(Timeout.Infinite, ct);

        var reply = await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"Simulator"}"""));

        Assert.That((reply.Ok, reply.Message), Is.EqualTo((false, "No answer within 5 s")));
    }

    [Test]
    public async Task Pollers_are_never_sent_to_the_test() {
        await using var server = await ServerFixture.StartAsync();
        ConnectionConfig? seen = null;
        server.RequestSeams.ConnectionTest = (c, _) => { seen = c; return Task.CompletedTask; };

        await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"Simulator","pollers":[{"type":"AIU","cab":4}]}"""));

        Assert.That(seen!.Pollers, Is.Empty);
    }

    [Test]
    public async Task A_second_test_while_one_runs_is_503() {
        await using var server = await ServerFixture.StartAsync();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        server.RequestSeams.ConnectionTest = async (_, _) => { started.TrySetResult(); await release.Task; };

        var first = Test(server, """{"id":"a","plugin":"Simulator"}""");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = await Test(server, """{"id":"b","plugin":"Simulator"}""");
        release.SetResult();

        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(await second.Content.ReadAsStringAsync(), Does.Contain("a connection test is already running"));
        Assert.That((await first).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task A_test_sends_no_command_and_changes_no_config() {
        await using var server = await ServerFixture.StartAsync();
        var version = server.Store.Version;
        var latest = (await Json<EventHistoryReply>(await server.Http.GetAsync("/api/events/history?limit=1"))).Latest;

        await Json<ConnectionTestReply>(await Test(server, """{"id":"try","plugin":"Simulator"}"""));

        Assert.That(server.Store.Version, Is.EqualTo(version));
        Assert.That((await Json<EventHistoryReply>(await server.Http.GetAsync("/api/events/history?limit=1"))).Latest, Is.EqualTo(latest));
    }

    [Test]
    public async Task A_body_that_is_not_a_connection_is_400() {
        await using var server = await ServerFixture.StartAsync();

        Assert.That((await Test(server, "[1,2]")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Test(server, "{nope")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task The_system_routes_need_the_token_when_one_is_set() {
        await using var server = await ServerFixture.StartAsync("s3cret");

        Assert.That((await server.Http.GetAsync("/api/system/ports")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await server.Http.GetAsync("/api/system/plugins")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await Test(server, "{}")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
