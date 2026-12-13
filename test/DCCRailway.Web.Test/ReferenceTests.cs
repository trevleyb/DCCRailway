namespace DCCRailway.Web.Test;

// The one-API rule, enforced: the web app talks to the railway only through the API.
[TestFixture]
public class ReferenceTests {
    [Test]
    public void Web_does_not_reference_the_engine() {
        var refs = typeof(DCCRailway.Web.Shell.MainLayout).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToList();
        Assert.That(refs.Intersect(["DCCRailway.Service", "DCCRailway.Controller", "DCCRailway.Common"]), Is.Empty);
    }
}
