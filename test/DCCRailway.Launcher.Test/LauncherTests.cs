using DCCRailway.Launcher;
using DCCRailway.Launcher.Core;

namespace DCCRailway.Launcher.Test;

/// <summary>The launcher (2026-12-26): its settings, the checks it runs, what it reads of a layout and of a running server.</summary>
public class LauncherTests {
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("dcc-launch-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private string MakeLayout(string name = "layout", string railway = """{ "name": "Test Railway", "port": 8090 }""", string? connections = null) {
        var folder = Path.Combine(_dir, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "railway.json"), railway);
        if (connections is not null) File.WriteAllText(Path.Combine(folder, "connections.json"), connections);
        return folder;
    }

    /// <summary>An install with a server and a web app that exist, outside any source tree.</summary>
    private Install MakeInstall() {
        var server = Path.Combine(_dir, "dcc-server", Install.Exe("dcc-server"));
        Directory.CreateDirectory(Path.Combine(_dir, "dcc-server", "wwwroot", "_framework"));
        File.WriteAllText(server, "");
        File.WriteAllText(Path.Combine(_dir, "dcc-server", "wwwroot", "index.html"), "");
        return Install.Find(new LauncherSettings(), _dir, _dir);
    }

    private static Checks Quiet(LauncherSettings settings, Install install, Func<IReadOnlyList<string>>? ports = null, bool portFree = true, bool debug = false) =>
        new(settings, install, debug) {
            SerialPorts = ports ?? (() => []), Answers = (_, _, _) => Task.FromResult(false), PortIsFree = _ => portFree,
            OursAnswers = _ => Task.FromResult(false), RunLayoutCheck = (_, _) => Task.FromResult((0, "ok"))
        };

    [Test]
    public void Settings_are_kept_in_a_file_and_read_back() {
        var path = Path.Combine(_dir, "sub", "launcher.json");
        Assert.That(SettingsFile.Load(path), Is.EqualTo(new LauncherSettings()), "no file: the defaults");
        var settings = new LauncherSettings { Layout = "/rail/chelsea", Port = 8080, Token = "secret", StartWithLauncher = true };
        SettingsFile.Save(path, settings);
        Assert.That(SettingsFile.Load(path), Is.EqualTo(settings));
        Assert.That(File.ReadAllText(path), Does.Contain("\"layout\"").And.Not.Contain("\"server\""), "camel case; unset values left out");
    }

    [Test]
    public void A_settings_file_that_is_not_json_is_said_and_left_alone() {
        var path = Path.Combine(_dir, "launcher.json");
        File.WriteAllText(path, "{ not json");
        Assert.That(() => SettingsFile.Load(path), Throws.TypeOf<InvalidDataException>().With.Message.Contains("launcher.json"));
        var launch = new Launch(path, _dir, _dir);
        Assert.That(launch.LoadProblem, Does.Contain("not readable"));
        Assert.That(File.ReadAllText(path), Is.EqualTo("{ not json"));
    }

    [Test]
    public void Set_changes_one_setting_by_its_command_line_name() {
        var s = new LauncherSettings();
        Assert.That(Cli.Set(s, "port", "8080").Port, Is.EqualTo(8080));
        Assert.That(Cli.Set(s with { Port = 1 }, "port", "").Port, Is.Null);
        Assert.That(Cli.Set(s, "open-browser", "no").OpenBrowser, Is.False);
        Assert.That(Cli.Set(s, "token", "t").Token, Is.EqualTo("t"));
        Assert.That(Cli.Set(s, "layout", "rel").Layout, Is.EqualTo(Path.GetFullPath("rel")));
        Assert.That(() => Cli.Set(s, "port", "99999"), Throws.ArgumentException.With.Message.Contains("1 to 65535"));
        Assert.That(() => Cli.Set(s, "colour", "x"), Throws.ArgumentException.With.Message.Contains("no setting 'colour'"));
    }

    [Test]
    public void A_layout_gives_its_name_port_and_how_each_connection_links() {
        var folder = MakeLayout(connections: """
            { "version": 1, // comments are allowed
              "items": [
                { "id": "nce", "plugin": "NCEPowerPro", "settings": { "port": "/dev/cu.usb1", "baud": 9600 } },
                { "id": "ex", "plugin": "DccEx", "settings": { "link": "Network", "host": "10.0.0.5", "networkPort": 2560 } },
                { "id": "sim", "plugin": "Simulator" },
              ] }
            """);
        var layout = Layout.Read(folder);
        Assert.That((layout.Name, layout.Port), Is.EqualTo(("Test Railway", (int?)8090)));
        Assert.That(layout.Connections, Is.EqualTo(new[] {
            new LayoutConnection("nce", "NCEPowerPro", "/dev/cu.usb1", null, null),
            new LayoutConnection("ex", "DccEx", null, "10.0.0.5", 2560),
            new LayoutConnection("sim", "Simulator", null, null, null)
        }));
        Assert.That(layout.Connections[2].IsPractice, Is.True);
    }

    [Test]
    public async Task With_no_layout_the_checks_stop_the_start_and_offer_to_choose_one() {
        var checks = await Quiet(new LauncherSettings(), MakeInstall()).RunAsync();
        var layout = checks.Single(c => c.Name == "Layout");
        Assert.That((layout.State, layout.Fix), Is.EqualTo((CheckState.Problem, CheckFix.ChooseLayout)));
        Assert.That(checks.Where(c => c.Name is "Server" or "Web app").Select(c => c.State), Is.All.EqualTo(CheckState.Ok));

        var notOne = await Quiet(new LauncherSettings { Layout = _dir }, MakeInstall()).RunAsync();
        Assert.That(notOne.Single(c => c.Name == "Layout").Detail, Does.Contain("has no railway.json"));
    }

    [Test]
    public async Task A_serial_port_not_plugged_in_is_worth_knowing_but_does_not_stop_the_start() {
        var folder = MakeLayout(connections: """{ "items": [ { "id": "nce", "plugin": "NCEPowerPro", "settings": { "port": "COM9" } } ] }""");
        var settings = new LauncherSettings { Layout = folder };
        var missing = (await Quiet(settings, MakeInstall(), () => ["COM3"]).RunAsync()).Single(c => c.Name == "Connection nce");
        Assert.That(missing.State, Is.EqualTo(CheckState.Warning));
        Assert.That(missing.Detail, Does.Contain("COM9 is not plugged in").And.Contain("Plugged in: COM3"));
        var there = (await Quiet(settings, MakeInstall(), () => ["COM9"]).RunAsync()).Single(c => c.Name == "Connection nce");
        Assert.That(there.State, Is.EqualTo(CheckState.Ok));
    }

    [Test]
    public async Task A_port_in_use_offers_a_free_one_and_our_own_server_is_said_as_running() {
        var settings = new LauncherSettings { Layout = MakeLayout() };
        var taken = new Checks(settings, MakeInstall()) {
            SerialPorts = () => [], PortIsFree = p => p != 8090, OursAnswers = _ => Task.FromResult(false), RunLayoutCheck = (_, _) => Task.FromResult((0, ""))
        };
        var port = (await taken.RunAsync()).Single(c => c.Name == "Port");
        Assert.That((port.State, port.Fix, port.FreePort), Is.EqualTo((CheckState.Problem, CheckFix.ChoosePort, (int?)8091)), "the layout's port, 8090, is taken");

        var running = new Checks(settings, MakeInstall()) {
            SerialPorts = () => [], PortIsFree = _ => false, OursAnswers = _ => Task.FromResult(true), RunLayoutCheck = (_, _) => Task.FromResult((0, ""))
        };
        Assert.That((await running.RunAsync()).Single(c => c.Name == "Port").State, Is.EqualTo(CheckState.Warning));
    }

    [Test]
    public async Task The_layout_check_reports_its_errors_and_warnings() {
        var settings = new LauncherSettings { Layout = MakeLayout() };
        var install = MakeInstall() with { Cli = "dcc" };
        var bad = new Checks(settings, install) {
            SerialPorts = () => [], PortIsFree = _ => true, RunLayoutCheck = (_, _) => Task.FromResult((1, "error: turnout t1 has no connection\nerror: loco 3 twice\n"))
        };
        var check = (await bad.RunAsync()).Single(c => c.Name == "Layout check");
        Assert.That(check.State, Is.EqualTo(CheckState.Problem));
        Assert.That(check.Detail, Is.EqualTo("error: turnout t1 has no connection error: loco 3 twice"));
        var warned = new Checks(settings, install) { SerialPorts = () => [], PortIsFree = _ => true, RunLayoutCheck = (_, _) => Task.FromResult((0, "warning: an empty panel\n")) };
        Assert.That((await warned.RunAsync()).Single(c => c.Name == "Layout check").State, Is.EqualTo(CheckState.Warning));
    }

    [Test]
    public void Programs_are_found_beside_the_launcher_and_the_settings_win() {
        var install = MakeInstall();
        Assert.That(install.Server, Is.EqualTo(Path.Combine(_dir, "dcc-server", Install.Exe("dcc-server"))));
        Assert.That(install.WebRoot, Is.EqualTo(Path.Combine(_dir, "dcc-server", "wwwroot")));
        Assert.That(install.Repo, Is.Null);
        var own = Install.Find(new LauncherSettings { Server = "/opt/x/dcc-server", WebRoot = "/opt/x/web" }, _dir, _dir);
        Assert.That((own.Server, own.WebRoot), Is.EqualTo(("/opt/x/dcc-server", Path.GetFullPath("/opt/x/web"))));
    }

    [Test]
    public void A_mac_app_runs_its_own_programs_even_when_built_inside_the_source_tree() {
        File.WriteAllText(Path.Combine(_dir, "DCCRailway.sln"), "");
        var contents = Path.Combine(_dir, "dist", "pkg", "DCCRailway.app", "Contents");
        var macos = Path.Combine(contents, "MacOS");
        Directory.CreateDirectory(macos);
        Directory.CreateDirectory(Path.Combine(contents, "Resources", "dcc-server", "wwwroot", "_framework"));
        File.WriteAllText(Path.Combine(contents, "Resources", "dcc-server", "dcc-server"), "");
        File.WriteAllText(Path.Combine(contents, "Resources", "dcc-server", "wwwroot", "index.html"), "");
        var install = Install.Find(new LauncherSettings(), macos, _dir);
        Assert.That(install.Server, Is.EqualTo(Path.Combine(contents, "Resources", "dcc-server", "dcc-server")), "a full path, no ..");
        Assert.That(install.WebRoot, Is.EqualTo(Path.Combine(contents, "Resources", "dcc-server", "wwwroot")));
        Assert.That(install.Repo, Is.Null, "not compared with the source around it");
    }

    [Test]
    public void The_server_is_given_the_layout_port_web_app_and_the_stop_switch_but_never_the_token() {
        var install = new Install("/x/dcc-server", "/x/wwwroot", null, null);
        var args = ServerProcess.Arguments(new LauncherSettings { Layout = "/rail/demo", Token = "secret", Decoders = "/jmri/decoders" }, install, 8080);
        Assert.That(args, Is.EqualTo(new[] { Path.GetFullPath("/rail/demo"), "--port", "8080", "--web-root", "/x/wwwroot", "--decoders", "/jmri/decoders", "--stop-on-input-close" }));
    }

    [Test]
    public void The_servers_state_gives_the_layout_and_each_connection() {
        var status = ServerStatus.Parse("""
            { "config": { "name": "Chelsea and Balmain" },
              "connections": [ { "id": "nce", "plugin": "NCEPowerPro", "state": "connected", "power": true, "reason": null },
                               { "id": "sim", "plugin": "Simulator", "state": "faulted", "power": null, "reason": "no port" } ] }
            """);
        Assert.That(status.Layout, Is.EqualTo("Chelsea and Balmain"));
        Assert.That(status.Connections, Is.EqualTo(new[] {
            new ConnectionStatus("nce", "NCEPowerPro", "connected", true, null), new ConnectionStatus("sim", "Simulator", "faulted", null, "no port")
        }));
    }

    [Test]
    public async Task Check_on_the_command_line_marks_what_stops_the_start() {
        var settingsPath = Path.Combine(_dir, "launcher.json");
        MakeInstall();
        await using var launch = new Launch(settingsPath, _dir, _dir);
        var output = new StringWriter();
        var code = await Cli.RunAsync(["check"], launch, output, new StringReader(""), interactive: false);
        Assert.That(code, Is.EqualTo(1));
        Assert.That(output.ToString(), Does.Contain("STOP  Layout: No layout chosen yet."));
    }

    [Test]
    public async Task Set_on_the_command_line_saves_and_says_where() {
        var settingsPath = Path.Combine(_dir, "launcher.json");
        await using var launch = new Launch(settingsPath, _dir, _dir);
        var output = new StringWriter();
        Assert.That(await Cli.RunAsync(["set", "port", "8085"], launch, output, new StringReader(""), false), Is.Zero);
        Assert.That(SettingsFile.Load(settingsPath).Port, Is.EqualTo(8085));
        Assert.That(await Cli.RunAsync(["set", "port", "x"], launch, new StringWriter(), new StringReader(""), false), Is.EqualTo(2));
    }
}

/// <summary>User, 2026-12-27: building is only for working on DCCRailway itself, so it is offered only with --debug.</summary>
public class DebugModeTests {
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("dcc-launch-debug-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private Checks Make(bool debug) {
        File.WriteAllText(Path.Combine(_dir, "DCCRailway.sln"), "");
        var install = new Install(null, null, null, _dir); // a source tree with nothing built
        return new Checks(new LauncherSettings(), install, debug) {
            SerialPorts = () => [], Answers = (_, _, _) => Task.FromResult(false), PortIsFree = _ => true,
            OursAnswers = _ => Task.FromResult(false), RunLayoutCheck = (_, _) => Task.FromResult((0, "ok"))
        };
    }

    [Test]
    public async Task Without_debug_a_missing_server_offers_no_build() {
        var server = (await Make(debug: false).RunAsync()).Single(c => c.Name == "Server");
        Assert.Multiple(() => {
            Assert.That(server.Fix, Is.EqualTo(CheckFix.None));
            Assert.That(server.Detail, Does.Contain("--debug"));
        });
    }

    [Test]
    public async Task With_debug_a_missing_server_offers_a_build() {
        var server = (await Make(debug: true).RunAsync()).Single(c => c.Name == "Server");
        Assert.That((server.State, server.Fix), Is.EqualTo((CheckState.Problem, CheckFix.Build)));
    }

    [Test]
    public async Task Build_on_the_command_line_needs_debug() {
        await using var launch = new Launch(Path.Combine(_dir, "launcher.json"), _dir, _dir);
        var output = new StringWriter();
        var code = await Cli.RunAsync(["build"], launch, output, new StringReader(""), interactive: false);
        Assert.Multiple(() => {
            Assert.That(code, Is.Not.EqualTo(0));
            Assert.That(output.ToString(), Does.Contain("--debug"));
        });
    }

    [Test]
    public void Debug_is_taken_out_of_the_arguments() {
        Assert.Multiple(() => {
            Assert.That(Cli.SplitDebug(["--debug"]), Is.EqualTo((true, Array.Empty<string>())));
            Assert.That(Cli.SplitDebug(["start", "--debug"]), Is.EqualTo((true, new[] { "start" })));
            Assert.That(Cli.SplitDebug(["check"]), Is.EqualTo((false, new[] { "check" })));
        });
    }
}

/// <summary>User, 2026-12-27: a layouts folder in Settings, a choice of its layouts on Status, and the port and token filled in.</summary>
public class LayoutsAndDefaultsTests {
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("dcc-launch-layouts-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private string MakeLayout(string folder, string railway) {
        var path = Path.Combine(_dir, folder);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "railway.json"), railway);
        return path;
    }

    [Test]
    public void The_layouts_in_a_folder_are_its_folders_with_railway_json_by_name() {
        MakeLayout("chelsea", """{ "name": "Chelsea and Balmain" }""");
        MakeLayout("test", """{ "version": 1 }""");
        Directory.CreateDirectory(Path.Combine(_dir, "logs"));
        var found = Layout.In(_dir);
        Assert.That(found.Select(l => (Path.GetFileName(l.Folder), l.Name)), Is.EqualTo(new (string, string?)[] { ("chelsea", "Chelsea and Balmain"), ("test", null) }));
    }

    [Test]
    public void A_missing_layouts_folder_has_none() => Assert.That(Layout.In(Path.Combine(_dir, "nowhere")), Is.Empty);

    [Test]
    public async Task The_layouts_folder_is_the_settings_own_else_the_one_holding_the_layout() {
        var chelsea = MakeLayout("chelsea", "{}");
        await using var chosen = new Launch(Path.Combine(_dir, "a.json"), _dir, _dir);
        chosen.Save(chosen.Settings with { Layout = chelsea });
        Assert.That(chosen.LayoutsFolder, Is.EqualTo(_dir));
        chosen.Save(chosen.Settings with { Layouts = "/somewhere/else" });
        Assert.That(chosen.LayoutsFolder, Is.EqualTo("/somewhere/else"));
    }

    [Test]
    public void The_port_is_the_settings_else_the_layouts_else_8080() {
        var install = new Install(null, null, null, null);
        var layout = new Layout(_dir, null, 8090, []);
        Assert.Multiple(() => {
            Assert.That(new Checks(new LauncherSettings { Port = 9000 }, install).Port(layout), Is.EqualTo(9000));
            Assert.That(new Checks(new LauncherSettings(), install).Port(layout), Is.EqualTo(8090));
            Assert.That(new Checks(new LauncherSettings(), install).Port(null), Is.EqualTo(8080));
        });
    }

    [Test]
    public async Task A_token_is_made_the_first_time_and_kept() {
        var file = Path.Combine(_dir, "launcher.json");
        string token;
        await using (var first = new Launch(file, _dir, _dir)) token = first.Settings.Token!;
        await using var second = new Launch(file, _dir, _dir);
        Assert.Multiple(() => {
            Assert.That(token, Has.Length.GreaterThanOrEqualTo(12));
            Assert.That(second.Settings.Token, Is.EqualTo(token));
        });
    }

    [Test]
    public async Task A_token_cleared_on_purpose_stays_cleared_and_the_browser_gets_the_plain_address() {
        var file = Path.Combine(_dir, "launcher.json");
        SettingsFile.Save(file, new LauncherSettings { Token = "" });
        await using var launch = new Launch(file, _dir, _dir);
        Assert.Multiple(() => {
            Assert.That(launch.Settings.Token, Is.EqualTo(""));
            Assert.That(launch.BrowserAddress.Fragment, Is.Empty);
        });
    }

    [Test]
    public async Task The_browser_is_given_the_token_in_the_address() {
        var file = Path.Combine(_dir, "launcher.json");
        SettingsFile.Save(file, new LauncherSettings { Token = "a b" });
        await using var launch = new Launch(file, _dir, _dir);
        Assert.That(launch.BrowserAddress.Fragment, Is.EqualTo("#token=a%20b"));
    }

    [Test]
    public void Set_token_to_nothing_means_no_token() =>
        Assert.That(Cli.Set(new LauncherSettings { Token = "x" }, "token", "").Token, Is.EqualTo(""));

    [Test]
    public void Set_layouts_takes_a_folder() =>
        Assert.That(Cli.Set(new LauncherSettings(), "layouts", _dir).Layouts, Is.EqualTo(_dir));
}

/// <summary>User, 2026-12-27: the launcher works with no layout yet and makes a new one.</summary>
public class NewLayoutTests {
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("dcc-launch-new-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private Launch Make() {
        var launch = new Launch(Path.Combine(_dir, "launcher.json"), _dir, _dir);
        launch.Save(launch.Settings with { Layouts = Path.Combine(_dir, "railways") });
        return launch;
    }

    [Test]
    public async Task A_new_layout_is_a_folder_in_the_layouts_folder_with_its_name_and_is_chosen() {
        await using var launch = Make();
        var folder = launch.NewLayout("Chelsea Test Track");
        Assert.Multiple(() => {
            Assert.That(folder, Is.EqualTo(Path.Combine(_dir, "railways", "chelsea-test-track")));
            Assert.That(Layout.Read(folder).Name, Is.EqualTo("Chelsea Test Track"));
            Assert.That(launch.Settings.Layout, Is.EqualTo(folder));
        });
    }

    [Test]
    public async Task A_new_layout_never_overwrites_one_that_is_there() {
        await using var launch = Make();
        launch.NewLayout("Yard");
        Assert.That(() => launch.NewLayout("yard"), Throws.InvalidOperationException.With.Message.Contains("already"));
    }

    [Test]
    public async Task A_new_layout_needs_a_name_with_a_letter_or_digit() {
        await using var launch = Make();
        Assert.That(() => launch.NewLayout("  /  "), Throws.ArgumentException);
    }

    [Test]
    public async Task New_on_the_command_line_makes_and_chooses_it() {
        await using var launch = Make();
        var output = new StringWriter();
        var code = await Cli.RunAsync(["new", "Test", "Layout"], launch, output, new StringReader(""), interactive: false);
        Assert.Multiple(() => {
            Assert.That(code, Is.EqualTo(0));
            Assert.That(launch.Settings.Layout, Does.EndWith("test-layout"));
            Assert.That(output.ToString(), Does.Contain("test-layout"));
        });
    }
}
