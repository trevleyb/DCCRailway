using DCCRailway.Web.Editing;

namespace DCCRailway.Web.Test;

/// <summary>The common patterns written as rule-book text: a block signal and a signal at a turnout.</summary>
public class RuleTemplatesTests {
    [Test]
    public void Block_text_matches_the_demo_books_block_signal() {
        var text = RuleTemplates.Text(RuleTemplate.Block, "yard-exit", "Stop", ["Stop", "Approach", "Clear"]);

        Assert.That(text, Is.EqualTo(
            "pattern yard-exit(next, nextSignal)\n" +
            "  when next is occupied   -> Stop\n" +
            "  when nextSignal is Stop -> Approach\n" +
            "  otherwise               -> Clear\n"));
    }

    [Test]
    public void Turnout_text_has_seven_rules() {
        var text = RuleTemplates.Text(RuleTemplate.Turnout, "junction", "Stop",
            ["Stop", "Stop", "Approach", "Clear", "Stop", "Medium to Approach", "Medium to Clear"]);

        Assert.That(text, Is.EqualTo(
            "pattern junction(next, turnout, diverging, nextSignal, divSignal)\n" +
            "  when turnout is unknown      -> Stop\n" +
            "  when turnout is normal\n" +
            "    when next is occupied      -> Stop\n" +
            "    when nextSignal is Stop    -> Approach\n" +
            "    otherwise                  -> Clear\n" +
            "  when turnout is thrown\n" +
            "    when diverging is occupied -> Stop\n" +
            "    when divSignal is Stop     -> Medium to Approach\n" +
            "    otherwise                  -> Medium to Clear\n"));
        Assert.That(RuleTemplates.Cases(RuleTemplate.Turnout), Has.Count.EqualTo(7));
        Assert.That(RuleTemplates.Cases(RuleTemplate.Block), Is.EqualTo(new[] {
            "When the block ahead is occupied", "When the next signal shows stop", "Otherwise"
        }));
    }

    [Test]
    public void Aspects_that_are_not_plain_words_are_quoted() {
        var text = RuleTemplates.Text(RuleTemplate.Block, "x", "Stop and Proceed", ["Stop and Proceed", "Approach (slow)", "Clear"]);

        Assert.That(text, Is.EqualTo(
            "pattern x(next, nextSignal)\n" +
            "  when next is occupied                 -> \"Stop and Proceed\"\n" +
            "  when nextSignal is \"Stop and Proceed\" -> \"Approach (slow)\"\n" +
            "  otherwise                             -> Clear\n"));
    }

    [TestCase("", "a pattern needs a name")]
    [TestCase("yard exit", "the name is one word: letters, digits, - and _")]
    [TestCase("Block-Signal", "the book already has a pattern called Block-Signal")]
    [TestCase("yard_exit-2", null)]
    public void Problem_names_bad_names(string name, string? problem) {
        Assert.That(RuleTemplates.Problem(name, ["block-signal"]), Is.EqualTo(problem));
    }
}
