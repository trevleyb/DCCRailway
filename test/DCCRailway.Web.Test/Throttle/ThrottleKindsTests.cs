using DCCRailway.Service.Config;
using DCCRailway.Web.Components.Throttle.Kinds;

namespace DCCRailway.Web.Test.Throttle;

/// <summary>R7b: throttles are plug-ins, one kind per cab, registered in one place.</summary>
[TestFixture]
public class ThrottleKindsTests {
    [Test]
    public void Every_cab_has_one_kind() {
        Assert.Multiple(() => {
            Assert.That(ThrottleKinds.All.Select(k => k.Cab), Is.EquivalentTo(ThrottleLooks.Cabs).And.Unique);
            Assert.That(ThrottleKinds.For("nope").Cab, Is.EqualTo(ThrottleLooks.Simple), "an unknown cab draws as simple");
            Assert.That(ThrottleKinds.All.Select(k => k.Name), Is.EquivalentTo(new[] { "Simple", "Functions", "Diesel cab" }));
        });
    }

    [Test]
    public void Every_kind_body_takes_the_shared_parameters() {
        foreach (var kind in ThrottleKinds.All) {
            var names = kind.Body.GetProperties().Where(p => p.IsDefined(typeof(Microsoft.AspNetCore.Components.ParameterAttribute), false)).Select(p => p.Name);
            Assert.That(names, Is.SupersetOf(ThrottleKinds.BodyParameters), kind.Cab);
        }
    }

    [Test]
    public void The_functions_look_is_built_in() {
        Assert.That(ThrottleLooks.BuiltIn.Select(l => l.Cab), Does.Contain(ThrottleLooks.Functions));
        Assert.That(ThrottleLooks.DefaultControls(ThrottleLooks.Functions), Is.EqualTo(new[] { "stop", "functions" }));
    }
}
