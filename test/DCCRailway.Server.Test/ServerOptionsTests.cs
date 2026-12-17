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
}
