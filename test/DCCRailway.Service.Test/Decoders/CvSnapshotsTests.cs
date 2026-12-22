using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Decoders;
using Microsoft.Extensions.Time.Testing;

namespace DCCRailway.Service.Test.Decoders;

/// <summary>Saved copies of a loco's decoder values, one file each in the layout's <c>cv-snapshots/</c>.</summary>
[TestFixture]
public class CvSnapshotsTests {
    private string _folder = "";
    private FakeTimeProvider _time = null!;

    private static readonly RailwayConfig Config = new() { Locos = [new LocoConfig("gp9", 3, null), new LocoConfig("rs3", 4, null)] };

    private static CvSnapshotRequest Two(string? note = null) => new([new CvValue(1, 3), new CvValue(29, 6)], "Test_Works_Sounder:S1", note);

    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-snapshots-").FullName;
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 9, 30, 0, TimeSpan.Zero));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    private CvSnapshots Store() => new(_folder, _time);

    [Test]
    public void A_save_is_listed_and_read_back() {
        var saved = Store().Save(Config, "gp9", Two("before the sound swap"));

        var list = Store().List(Config, "gp9");
        var read = Store().Get(Config, "gp9", saved.Name);

        Assert.That(saved.Name, Does.StartWith("gp9-20261222-"));
        Assert.That(File.Exists(Path.Combine(_folder, CvSnapshots.Folder, saved.Name + ".json")), Is.True);
        Assert.That(list.Select(s => (s.Name, s.Count, s.Decoder, s.Note)), Is.EqualTo(new[] { (saved.Name, 2, "Test_Works_Sounder:S1", "before the sound swap") }));
        Assert.That((read.Loco, read.Address, read.Cvs), Is.EqualTo(("gp9", 3, (IReadOnlyList<CvValue>)[new CvValue(1, 3), new CvValue(29, 6)])));
        Assert.That(read.SavedAt, Is.EqualTo(_time.GetUtcNow()));
    }

    [Test] // the 8B review: two saves at once both took the same free name, and the second gave a 500
    public void Saves_made_together_in_one_second_each_get_a_name() {
        var store = Store();

        var names = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => names.Add(store.Save(Config, "gp9", Two()).Name));

        Assert.That(names.Distinct().Count(), Is.EqualTo(8));
        Assert.That(store.List(Config, "gp9"), Has.Count.EqualTo(8));
    }

    [Test]
    public void Two_saves_in_one_second_get_different_names() {
        var first = Store().Save(Config, "gp9", Two());
        var second = Store().Save(Config, "gp9", Two());

        Assert.That(second.Name, Is.EqualTo(first.Name + "-2"));
        Assert.That(Store().List(Config, "gp9"), Has.Count.EqualTo(2));
    }

    [Test]
    public void List_is_newest_first_and_only_that_locos() {
        var older = Store().Save(Config, "gp9", Two());
        _time.Advance(TimeSpan.FromMinutes(1));
        var newer = Store().Save(Config, "gp9", Two());
        Store().Save(Config, "rs3", Two());

        Assert.That(Store().List(Config, "gp9").Select(s => s.Name), Is.EqualTo(new[] { newer.Name, older.Name }));
    }

    [Test]
    public void A_copy_saved_before_a_rename_is_listed_under_the_new_id() {
        var saved = Store().Save(Config, "gp9", Two());
        var renamed = Config with { Locos = [new LocoConfig("geep", 3, null), new LocoConfig("rs3", 4, null)] };

        Assert.That(Store().List(renamed, "geep").Select(s => s.Name), Is.EqualTo(new[] { saved.Name }));
        Assert.That(Store().Get(renamed, "geep", saved.Name).Cvs, Has.Count.EqualTo(2));
        Assert.That(Store().List(renamed, "rs3"), Is.Empty, "another loco's address does not match");
    }

    [Test]
    public void A_copy_of_a_loco_still_in_the_roster_stays_its_own() {
        Store().Save(Config, "gp9", Two());
        var sameAddress = Config with { Locos = [..Config.Locos, new LocoConfig("twin", 3, "simB")] };

        Assert.That(Store().List(sameAddress, "twin"), Is.Empty);
    }

    private static IEnumerable<TestCaseData> Limits() {
        yield return new TestCaseData(new CvSnapshotRequest([])).SetName("no CVs");
        yield return new TestCaseData(new CvSnapshotRequest([new CvValue(0, 1)])).SetName("CV 0");
        yield return new TestCaseData(new CvSnapshotRequest([new CvValue(1025, 1)])).SetName("CV 1025");
        yield return new TestCaseData(new CvSnapshotRequest([new CvValue(3, 1), new CvValue(3, 2)])).SetName("CV 3 twice");
        yield return new TestCaseData(new CvSnapshotRequest([new CvValue(3, 1)], null, new string('n', 201))).SetName("a long note");
    }

    [TestCaseSource(nameof(Limits))]
    public void Limits_are_refused(CvSnapshotRequest request) =>
        Assert.Throws<FormatException>(() => Store().Save(Config, "gp9", request));

    [Test]
    public void An_unknown_loco_is_said() {
        Assert.Throws<UnknownEntityException>(() => Store().Save(Config, "nobody", Two()));
        Assert.Throws<UnknownEntityException>(() => Store().List(Config, "nobody"));
    }

    [TestCase("../railway")]
    [TestCase("gp9-x/../../y")]
    [TestCase("a\\b")]
    [TestCase("gp9-20261222-093000.json")]
    [TestCase("")]
    public void A_name_that_is_not_a_plain_file_name_is_unknown(string name) {
        Store().Save(Config, "gp9", Two());

        Assert.Throws<UnknownEntityException>(() => Store().Get(Config, "gp9", name));
        Assert.Throws<UnknownEntityException>(() => Store().Delete(Config, "gp9", name));
    }

    [Test]
    public void Another_locos_copy_is_unknown_under_this_one() {
        var theirs = Store().Save(Config, "rs3", Two());

        Assert.Throws<UnknownEntityException>(() => Store().Get(Config, "gp9", theirs.Name));
    }

    [Test]
    public void Delete_removes_it() {
        var saved = Store().Save(Config, "gp9", Two());

        Store().Delete(Config, "gp9", saved.Name);

        Assert.That(Store().List(Config, "gp9"), Is.Empty);
        Assert.Throws<UnknownEntityException>(() => Store().Get(Config, "gp9", saved.Name));
    }

    [Test]
    public void A_broken_file_is_skipped_when_listing() {
        var saved = Store().Save(Config, "gp9", Two());
        File.WriteAllText(Path.Combine(_folder, CvSnapshots.Folder, "gp9-broken.json"), "{ not json");

        Assert.That(Store().List(Config, "gp9").Select(s => s.Name), Is.EqualTo(new[] { saved.Name }));
    }

    [Test]
    public void No_folder_yet_lists_nothing() => Assert.That(Store().List(Config, "gp9"), Is.Empty);
}
