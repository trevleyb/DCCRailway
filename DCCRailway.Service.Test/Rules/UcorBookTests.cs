using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Rules;
using Serilog.Core;

namespace DCCRailway.Service.Test.Rules;

/// <summary>The shipped UCOR 1970s book and its sample layout (DCCRailway.Cli/Samples).</summary>
[TestFixture]
public class UcorBookTests
{
    private const string BookName = "ucor-1970s";

    private static string Samples => Path.Combine(AppContext.BaseDirectory, "Samples");

    private static RuleLibraryLoad LoadBook() => RuleLibrary.Load(["rules/ucor-1970s.rules"], Samples);

    [Test]
    public void UcorBook_LoadsWithNoErrors()
    {
        var load = LoadBook();

        Assert.That(load.Diagnostics, Is.Empty, string.Join("\n", load.Diagnostics));
        Assert.That(load.Library.TryGetBook(BookName, out var book), Is.True);
        Assert.That(book.StopAspect, Is.EqualTo("Stop"));
        Assert.That(book.Aspects.Values.Select(a => a.Name), Is.SupersetOf(new[]
        {
            "Clear", "Clear to Limited", "Clear to Medium", "Clear to Slow", "Clear to Stop", "Medium to Clear",
            "Medium to Stop", "Slow to Clear", "Slow to Stop", "Restricting", "Stop"
        }));
        Assert.That(book.Patterns.Keys, Is.SupersetOf(new[]
        {
            "block-signal", "turnout-signal-medium", "turnout-signal-slow", "turnout-signal-limited"
        }));
    }

    [Test]
    public void UcorSample_ConfigCheckIsClean()
    {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));

        var check = ConfigValidator.Check(ConfigLoader.Load(Path.Combine(Samples, "ucor-sample.json")), registry);

        Assert.Multiple(() =>
        {
            Assert.That(check.Errors, Is.Empty, string.Join("\n", check.Errors));
            Assert.That(check.Warnings, Has.All.Contains("has no feedback"), string.Join("\n", check.Warnings));
        });
    }

    [TestCase("block-signal")]
    [TestCase("turnout-signal-medium")]
    [TestCase("turnout-signal-slow")]
    [TestCase("turnout-signal-limited")]
    public void UcorPattern_TableHasNoUncoveredOrUnreachableCases(string pattern)
    {
        Assert.That(LoadBook().Library.TryGetBook(BookName, out var book), Is.True);
        var aspects = book.Aspects.Values.Select(a => a.Name).ToList();

        // As `rules table` builds it: signal slots take the book's aspects, and an unknown signal reads as stop.
        var table = RuleTable.Build(book.Patterns[pattern], book, _ => aspects, _ => book.StopAspect);

        Assert.Multiple(() =>
        {
            Assert.That(table.TooLarge, Is.False);
            Assert.That(table.Uncovered, Is.Empty);
            Assert.That(table.Unreachable, Is.Empty);
        });
    }
}
