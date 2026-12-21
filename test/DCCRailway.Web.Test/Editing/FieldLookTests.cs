using System.Text.RegularExpressions;

namespace DCCRailway.Web.Test.Editing;

/// <summary>Every field looks alike: its label above the box, never floating inside it.</summary>
[TestFixture]
public class FieldLookTests {
    [Test] // a floating label overlapped Feedback's "None" (its value is empty)
    public void Every_form_field_keeps_its_label_above() {
        var root = Path.Combine(Repo.Root, "src", "DCCRailway.Web");
        var fields = Directory.EnumerateFiles(root, "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"<RadzenFormField\b[^>]*>").Select(m => (File: Path.GetFileName(f), Tag: m.Value)))
            .ToList();
        Assert.That(fields, Is.Not.Empty);
        Assert.That(fields.Where(f => !f.Tag.Contains("AllowFloatingLabel=\"false\"")).Select(f => f.File), Is.Empty);
    }
}
