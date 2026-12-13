namespace DCCRailway.Server.Test;

[TestFixture]
public class ServerOptionsTests {
    private static string? NoEnvironment(string _) => null;

    [Test]
    public void Parse_Defaults() {
        var options = ServerOptions.Parse(["/srv/layout"], NoEnvironment);

        Assert.That(options, Is.EqualTo(new ServerOptions("/srv/layout", "http://0.0.0.0:5000", null)));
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
    public void Web_root_is_parsed() =>
        Assert.That(ServerOptions.Parse(["cfg", "--web-root", "/srv/web"]).WebRoot, Is.EqualTo("/srv/web"));

    [Test]
    public void Web_root_needs_a_value() =>
        Assert.That(() => ServerOptions.Parse(["cfg", "--web-root"]), Throws.ArgumentException.With.Message.EqualTo("--web-root needs a value"));
}
