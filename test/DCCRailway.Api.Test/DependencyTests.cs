namespace DCCRailway.Api.Test;

/// <summary>The wire types live in <c>DCCRailway.Api</c>, which needs nothing but the framework, so a browser can load it.</summary>
public class DependencyTests {
    [Test]
    public void Api_references_only_the_framework() {
        var refs = typeof(DCCRailway.Service.Api.ApiJson).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.That(refs, Has.All.Matches<string>(n => n.StartsWith("System", StringComparison.Ordinal) || n == "netstandard" || n == "mscorlib"));
    }

    [TestCase(typeof(DCCRailway.Service.Config.RailwayConfig))]
    [TestCase(typeof(DCCRailway.Service.Config.ConfigEdit))]
    [TestCase(typeof(DCCRailway.Service.Config.EditResult))]
    [TestCase(typeof(DCCRailway.Controller.Connections.Events.RailwayEvent))]
    [TestCase(typeof(DCCRailway.Controller.Connections.ConnectionState))]
    [TestCase(typeof(DCCRailway.Common.Types.DCCTurnoutState))]
    [TestCase(typeof(DCCRailway.Service.Routes.RouteState))]
    [TestCase(typeof(DCCRailway.Service.Rules.SignalExplanation))]
    [TestCase(typeof(DCCRailway.Service.Turnouts.TurnoutSendTimeoutException))]
    public void Wire_type_lives_in_the_api_assembly(Type type) =>
        Assert.That(type.Assembly.GetName().Name, Is.EqualTo("DCCRailway.Api"));
}
