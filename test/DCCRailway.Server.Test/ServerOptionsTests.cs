namespace DCCRailway.Server.Test;

[TestFixture]
public class ServerOptionsTests {
    private static string? NoEnvironment(string _) => null;

    [Test]
    public void Parse_Defaults() {
        var options = ServerOptions.Parse(["/srv/layout"], NoEnvironment);

        Assert.That(options, Is.EqualTo(new ServerOptions("/srv/layout", null, null)), "no address given: the folder's port or the default decides");
    }

    [Test]
    public void Parse_TokenFlag_BeatsEnvironment() {
        var options = ServerOptions.Parse(["/srv/layout", "--token", "flag", "--urls", "http://*:6000"], _ => "env");

        Assert.That(options.Token, Is.EqualTo("flag"));
        Assert.That(options.Urls, Is.EqualTo("http://*:6000"));
    }

    [Test]
    public void Parse_TokenFromEnvironment() =>
        Assert.That(ServerOptions.Parse(["/srv/layout"], name => name == "DCC_TOKEN" ? "env" : null).Token, Is.EqualTo("env"));

    [Test]
    public void Parse_ToString_NeverShowsToken() =>
        Assert.That(ServerOptions.Parse(["/srv/layout", "--token", "s3cret"], NoEnvironment).ToString(), Does.Not.Contain("s3cret"));

    [Test]
    public void Parse_BadArguments_Throw() {
        foreach (var args in new[] { Array.Empty<string>(), ["a", "b"], ["a", "--token"], ["a", "--nope"] })
            Assert.Throws<ArgumentException>(() => ServerOptions.Parse(args, NoEnvironment), string.Join(" ", args));
    }

    [Test]
    public void Layouts_root_makes_the_folder_optional_and_a_name() {
        var none = ServerOptions.Parse(["--layouts", "/srv/layouts"], NoEnvironment);
        var named = ServerOptions.Parse(["--layouts", "/srv/layouts", "club"], NoEnvironment);

        Assert.That((none.LayoutsRoot, none.Layout, none.ConfigFolder), Is.EqualTo(("/srv/layouts", (string?)null, "")));
        Assert.That((named.LayoutsRoot, named.Layout), Is.EqualTo(("/srv/layouts", "club")));
        Assert.Throws<ArgumentException>(() => ServerOptions.Parse(["--layouts", "/srv/layouts", "a/b"], NoEnvironment));
        Assert.Throws<ArgumentException>(() => ServerOptions.Parse(["--layouts"], NoEnvironment));
        Assert.That(ServerOptions.Usage, Does.Contain("       dcc-server --layouts <folder> [<layout>] [options]"));
    }

    [Test]
    public void The_starting_layout_is_the_named_one_else_the_last_loaded_else_the_first() {
        var root = Directory.CreateTempSubdirectory("dcc-options-").FullName;
        try {
            foreach (var name in new[] { "b", "A", "c" }) {
                Directory.CreateDirectory(Path.Combine(root, name));
                File.WriteAllText(Path.Combine(root, name, "railway.json"), """{ "version": 1 }""");
            }
            ServerOptions Resolve(params string[] args) => ServerOptions.Parse(["--layouts", root, .. args], NoEnvironment).Resolve();

            Assert.That(Resolve().ConfigFolder, Is.EqualTo(Path.Combine(root, "A")));
            File.WriteAllText(Path.Combine(root, ".last-layout"), "c\n");
            Assert.That(Resolve().ConfigFolder, Is.EqualTo(Path.Combine(root, "c")));
            Assert.That(Resolve("b").ConfigFolder, Is.EqualTo(Path.Combine(root, "b")));
            Assert.That(Resolve("b").Resolve().ConfigFolder, Is.EqualTo(Path.Combine(root, "b")), "resolving twice changes nothing");
            Assert.That(() => Resolve("nope"), Throws.ArgumentException.With.Message.Contains("There is no layout 'nope'"));
            Assert.That(ServerOptions.Parse(["/srv/x"], NoEnvironment).Resolve().ConfigFolder, Is.EqualTo("/srv/x"));
        } finally {
            Directory.Delete(root, true);
        }
    }

    [Test] // R4b (spec §4b): without --layouts the folder's parent holds the layout sets
    public void A_folder_alone_keeps_its_parent_as_the_layouts_root() {
        var root = Directory.CreateTempSubdirectory("dcc-options-").FullName;
        try {
            var demo = Path.Combine(root, "demo");
            Directory.CreateDirectory(demo);
            File.WriteAllText(Path.Combine(demo, "railway.json"), """{ "version": 1 }""");
            var options = ServerOptions.Parse([demo], NoEnvironment).Resolve();
            Assert.Multiple(() => {
                Assert.That(options.ConfigFolder, Is.EqualTo(demo), "it still starts on the folder given");
                Assert.That(options.LayoutsRoot, Is.EqualTo(root));
                Assert.That(options.Layout, Is.EqualTo("demo"));
            });
        } finally {
            Directory.Delete(root, true);
        }
    }

    [TestCase("demo.json", true)]      // a single config file
    [TestCase("empty", false)]         // a folder that does not look like a layout yet
    [TestCase("demo/railway.json", true)]
    public void A_file_or_a_folder_that_is_no_layout_keeps_one_layout(string given, bool isFile) {
        var root = Directory.CreateTempSubdirectory("dcc-options-").FullName;
        try {
            var path = Path.Combine(root, given);
            Directory.CreateDirectory(isFile ? Path.GetDirectoryName(path)! : path);
            if (isFile) File.WriteAllText(path, """{ "version": 1 }""");
            var options = ServerOptions.Parse([path], NoEnvironment).Resolve();
            Assert.That((options.ConfigFolder, options.LayoutsRoot, options.Layout), Is.EqualTo((path, (string?)null, (string?)null)));
        } finally {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void A_folder_with_an_unusable_name_keeps_one_layout() {
        var root = Directory.CreateTempSubdirectory("dcc-options-").FullName;
        try {
            var odd = Path.Combine(root, ".hidden");
            Directory.CreateDirectory(odd);
            var options = ServerOptions.Parse([odd], NoEnvironment).Resolve();
            Assert.That((options.ConfigFolder, options.LayoutsRoot, options.Layout), Is.EqualTo((odd, (string?)null, (string?)null)));
        } finally {
            Directory.Delete(root, true);
        }
    }

    [TestCase("1", 1)]
    [TestCase("8080", 8080)]
    [TestCase("65535", 65535)]
    public void Port_is_parsed(string value, int port) =>
        Assert.That(ServerOptions.Parse(["cfg", "--port", value], NoEnvironment).Port, Is.EqualTo(port));

    [TestCase("0")]
    [TestCase("65536")]
    [TestCase("-1")]
    [TestCase("eighty")]
    [TestCase("80.5")]
    [TestCase("")]
    public void A_port_out_of_range_or_not_a_number_is_a_usage_error(string value) =>
        Assert.That(() => ServerOptions.Parse(["cfg", "--port", value], NoEnvironment),
            Throws.ArgumentException.With.Message.EqualTo($"--port must be a number from 1 to 65535, got '{value}'"));

    [Test]
    public void Port_needs_a_value() =>
        Assert.That(() => ServerOptions.Parse(["cfg", "--port"], NoEnvironment), Throws.ArgumentException.With.Message.EqualTo("--port needs a value"));

    [Test]
    public void The_usage_names_port_and_the_default() =>
        Assert.That(ServerOptions.Usage, Does.Contain("[--port <n>]").And.Contain("80"));

    // Which address wins: --urls, then --port, then railway.json's port, then the default (port 80).
    [TestCase(new[] { "cfg" }, null, "http://0.0.0.0:80")]
    [TestCase(new[] { "cfg" }, 8123, "http://0.0.0.0:8123")]
    [TestCase(new[] { "cfg", "--port", "9000" }, 8123, "http://0.0.0.0:9000")]
    [TestCase(new[] { "cfg", "--port", "9000" }, null, "http://0.0.0.0:9000")]
    [TestCase(new[] { "cfg", "--urls", "http://127.0.0.1:7000", "--port", "9000" }, 8123, "http://127.0.0.1:7000")]
    [TestCase(new[] { "cfg", "--urls", "http://127.0.0.1:7000" }, null, "http://127.0.0.1:7000")]
    public void The_address_used(string[] args, int? configPort, string expected) =>
        Assert.That(ServerOptions.Parse(args, NoEnvironment).AddressFor(configPort), Is.EqualTo(expected));

    [Test]
    public void The_default_address_is_port_80() => Assert.That(ServerOptions.DefaultUrls, Is.EqualTo("http://0.0.0.0:80"));

    [Test]
    public void Web_root_is_parsed() =>
        Assert.That(ServerOptions.Parse(["cfg", "--web-root", "/srv/web"]).WebRoot, Is.EqualTo("/srv/web"));

    [Test]
    public void Web_root_needs_a_value() =>
        Assert.That(() => ServerOptions.Parse(["cfg", "--web-root"]), Throws.ArgumentException.With.Message.EqualTo("--web-root needs a value"));
    // ---- the throttle port

    private static string? Throttle(string[] args, int? configPort = null) => ServerOptions.Parse(args, NoEnvironment).ThrottleAddressFor(configPort);

    [Test]
    public void The_throttle_port_is_the_main_port_plus_one_unless_told() {
        Assert.Multiple(() => {
            Assert.That(Throttle(["/l"]), Is.EqualTo("http://0.0.0.0:81"), "the default port 80, plus one");
            Assert.That(Throttle(["/l"], configPort: 5000), Is.EqualTo("http://0.0.0.0:5001"));
            Assert.That(Throttle(["/l", "--port", "8080"], configPort: 5000), Is.EqualTo("http://0.0.0.0:8081"));
            Assert.That(Throttle(["/l", "--throttle-port", "9000"]), Is.EqualTo("http://0.0.0.0:9000"));
            Assert.That(Throttle(["/l", "--throttle-port", "0"]), Is.Null, "0 turns it off");
            Assert.That(Throttle(["/l", "--urls", "http://127.0.0.1:6000"]), Is.Null, "--urls alone: off");
            Assert.That(Throttle(["/l", "--urls", "http://127.0.0.1:6000", "--throttle-port", "6001"]), Is.EqualTo("http://0.0.0.0:6001"));
            Assert.That(Throttle(["/l", "--throttle-urls", "http://127.0.0.1:7001", "--throttle-port", "0"]), Is.EqualTo("http://127.0.0.1:7001"),
                "--throttle-urls wins");
            Assert.That(Throttle(["/l", "--port", "65535"]), Is.Null, "no port above 65535");
        });
    }

    [Test]
    public void A_bad_throttle_port_is_refused() {
        var refused = Assert.Throws<ArgumentException>(() => ServerOptions.Parse(["/l", "--throttle-port", "70000"], NoEnvironment))!;
        Assert.That(refused.Message, Is.EqualTo("--throttle-port must be a number from 0 to 65535, got '70000'"));
        Assert.Throws<ArgumentException>(() => ServerOptions.Parse(["/l", "--throttle-token"], NoEnvironment));
    }

    [Test]
    public void The_throttle_token_comes_from_the_option_else_the_environment_and_is_never_shown() {
        var flagged = ServerOptions.Parse(["/l", "--throttle-token", "t0k"], name => name == "DCC_THROTTLE_TOKEN" ? "env" : null);
        var env = ServerOptions.Parse(["/l"], name => name == "DCC_THROTTLE_TOKEN" ? "env" : null);

        Assert.That((flagged.ThrottleToken, env.ThrottleToken), Is.EqualTo(("t0k", "env")));
        Assert.That(flagged.ToString(), Does.Not.Contain("t0k").And.Contain("ThrottleToken = set"));
        Assert.That(ServerOptions.Usage, Does.Contain("--throttle-port").And.Contain("--throttle-token").And.Contain("--throttle-urls"));
    }

    [Test] // R7a: the throttle app is gone; the throttle port serves the main app's driver page
    public void The_throttle_web_root_is_no_longer_an_option() {
        Assert.That(() => ServerOptions.Parse(["cfg", "--throttle-web-root", "/srv/throttle"]),
            Throws.ArgumentException.With.Message.EqualTo("unknown option --throttle-web-root"));
        Assert.That(ServerOptions.Usage, Does.Not.Contain("--throttle-web-root"));
    }

    [Test]
    public void Decoders_names_the_users_decoder_folder() {
        var options = ServerOptions.Parse(["cfg", "--decoders", "/Applications/JMRI/xml/decoders"]);

        Assert.That(options.DecodersFolder, Is.EqualTo("/Applications/JMRI/xml/decoders"));
        Assert.That(ServerOptions.Parse(["cfg"]).DecodersFolder, Is.Null);
        Assert.That(ServerOptions.Usage, Does.Contain("--decoders"));
        Assert.That(() => ServerOptions.Parse(["cfg", "--decoders"]), Throws.ArgumentException.With.Message.EqualTo("--decoders needs a value"));
    }

    [Test] // the launcher (2026-12-26) starts the server so, and stops it by closing its input
    public void Stop_on_input_close_is_a_switch() {
        Assert.That(ServerOptions.Parse(["cfg", "--stop-on-input-close"], NoEnvironment).StopOnInputClose, Is.True);
        Assert.That(ServerOptions.Parse(["cfg"], NoEnvironment).StopOnInputClose, Is.False);
        Assert.That(ServerOptions.Usage, Does.Contain("--stop-on-input-close"));
    }

    [Test]
    public async Task The_server_stops_when_its_input_ends_or_says_stop() {
        foreach (var input in new[] { "", "hello\nstop\nmore\n" }) {
            var lifetime = new FakeLifetime();
            await ServerHost.StopWhenInputEndsAsync(new StringReader(input), lifetime);
            Assert.That(lifetime.Stopped, Is.True, input.Length == 0 ? "ended" : "said stop");
        }
    }

    private sealed class FakeLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime {
        public bool Stopped { get; private set; }
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Stopped = true;
    }
}
