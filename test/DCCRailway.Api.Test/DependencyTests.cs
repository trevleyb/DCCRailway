namespace DCCRailway.Api.Test;

/// <summary>The wire types live in <c>DCCRailway.Api</c>, which needs nothing but the framework, so a browser can load it.</summary>
public class DependencyTests {
    /// <summary>A framework assembly a browser can load: not the serial ports (no browser has them).</summary>
    private static bool IsFramework(string name) =>
        (name.StartsWith("System", StringComparison.Ordinal) && !name.StartsWith("System.IO.Ports", StringComparison.Ordinal))
        || name == "netstandard" || name == "mscorlib";

    /// <summary>Nothing Serilog: the client logs through <c>Microsoft.Extensions.Logging</c>, and the host picks the sink.</summary>
    private static bool IsLogging(string name) =>
        name.StartsWith("Microsoft.Extensions.Logging", StringComparison.Ordinal);

    [Test]
    public void Api_references_only_the_framework() {
        var refs = typeof(DCCRailway.Service.Api.ApiJson).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.That(refs, Has.All.Matches<string>(IsFramework));
    }

    [Test]
    public void Client_references_only_api_and_the_framework() {
        var refs = typeof(DCCRailway.Client.RailwayApiClient).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.That(refs, Has.All.Matches<string>(n => n == "DCCRailway.Api" || IsFramework(n) || IsLogging(n)));
    }

    [TestCase("System.IO.Ports")]
    [TestCase("Serilog")]
    [TestCase("Serilog.Extensions.Logging")]
    [TestCase("DCCRailway.Service")]
    public void The_guards_refuse(string name) =>
        Assert.That(IsFramework(name) || IsLogging(name), Is.False);

    [TestCase(typeof(DCCRailway.Service.Config.RailwayConfig))]
    [TestCase(typeof(DCCRailway.Service.Config.ConfigEdit))]
    [TestCase(typeof(DCCRailway.Service.Config.EditResult))]
    [TestCase(typeof(DCCRailway.Service.Config.SensorNumbers))]
    [TestCase(typeof(DCCRailway.Controller.Connections.Events.RailwayEvent))]
    [TestCase(typeof(DCCRailway.Controller.Connections.ConnectionState))]
    [TestCase(typeof(DCCRailway.Common.Types.DCCTurnoutState))]
    [TestCase(typeof(DCCRailway.Service.Routes.RouteState))]
    [TestCase(typeof(DCCRailway.Service.Rules.SignalExplanation))]
    [TestCase(typeof(DCCRailway.Service.Turnouts.TurnoutSendTimeoutException))]
    public void Wire_type_lives_in_the_api_assembly(Type type) =>
        Assert.That(type.Assembly.GetName().Name, Is.EqualTo("DCCRailway.Api"));
}
