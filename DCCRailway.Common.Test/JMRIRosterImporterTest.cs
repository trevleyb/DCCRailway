using DCCRailway.Common.Converters.JMRI;
using DCCRailway.Common.Entities;
using Serilog;

namespace DCCRailway.Common.Test;

[TestFixture]
public class JMRIRosterImporterTest {
    [SetUp]
    public void SetUp() {
        _locomotives = new Locomotives();
    }

    private Locomotives _locomotives;

    [Test]
    public void ImportJMRIRoster() {
        var importer = new JmriRosterImporter(new LoggerConfiguration().CreateLogger());
        importer.Import(_locomotives, "roster.xml");
    }

    [Test]
    public void ImportJMRIRosterAndCheck() {
        var sw = new StreamWriter("corruptfile.xml");
        sw.WriteLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?");
        var importer = new JmriRosterImporter(new LoggerConfiguration().CreateLogger());
        Assert.That(() => importer.Import(_locomotives, "corruptfile.xml"), Throws.Exception);
    }

    [Test]
    public void InvalidFilename() {
        var importer = new JmriRosterImporter(new LoggerConfiguration().CreateLogger());
        Assert.That(() => importer.Import(_locomotives, "invalid.xml"), Throws.Exception);
    }

    [Test]
    public void InvalidFileFormat() {
        var sw = new StreamWriter("invalidfile.xml");
        sw.WriteLine("This is not a valid XML file");
        var importer = new JmriRosterImporter(new LoggerConfiguration().CreateLogger());
        Assert.That(() => importer.Import(_locomotives, "invalidfile.xml"), Throws.Exception);
    }
}