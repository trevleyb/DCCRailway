namespace DCCRailway.Web.Test;

// The one-API rule, enforced: the web app talks to the railway only through the API. Checked on the whole restored dependency
// graph (not the compiled references, which list only what the code happens to use), for both web projects.
[TestFixture]
public class ReferenceTests {
    private static readonly string[] Forbidden = ["DCCRailway.Service", "DCCRailway.Controller", "DCCRailway.Common", "System.IO.Ports"];

    [TestCase("DCCRailway.Web")]
    [TestCase("DCCRailway.Web.Wasm")]
    public void Web_does_not_reference_the_engine(string project) {
        var closure = Repo.Closure(project);
        Assert.That(closure, Does.Contain("DCCRailway.Client"), "the graph was read"); // guards against an empty or wrong file
        var bad = closure.Where(n => Forbidden.Contains(n, StringComparer.OrdinalIgnoreCase)
                                     || n.StartsWith("Serilog", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.That(bad, Is.Empty);
    }
}
