using DCCRailway.Cli;
using NUnit.Framework;

namespace DCCRailway.Service.Test;

[TestFixture]
public class CliLogFolderTests {
    static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        key => vars.FirstOrDefault(v => v.Key == key).Value;

    [Test]
    public void DccLogDir_WinsWhenSet() =>
        Assert.That(CliApp.ResolveLogFolder(Env(("DCC_LOG_DIR", "/var/log/dcc"), ("HOME", "/home/pi"))), Is.EqualTo("/var/log/dcc"));

    [Test]
    public void Default_IsTheUsersLogFolder_NeverTheAppFolder() {
        var folder = CliApp.ResolveLogFolder(Env(("HOME", "/home/pi")));
        var expected = OperatingSystem.IsMacOS()
            ? Path.Combine("/home/pi", "Library", "Logs", "DCCRailway")
            : Path.Combine("/home/pi", ".local", "state", "dccrailway", "logs");
        Assert.That(folder, Is.EqualTo(expected));
        Assert.That(folder, Does.Not.StartWith(AppContext.BaseDirectory));
    }

    [Test]
    public void XdgStateHome_IsUsedOffMac() {
        if (OperatingSystem.IsMacOS()) Assert.Ignore("macOS always uses ~/Library/Logs");
        Assert.That(CliApp.ResolveLogFolder(Env(("HOME", "/home/pi"), ("XDG_STATE_HOME", "/state"))),
                    Is.EqualTo(Path.Combine("/state", "dccrailway", "logs")));
    }
}
