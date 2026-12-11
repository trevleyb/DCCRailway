using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Test.Config;

/// <summary>The identity map of <see cref="ConfigEdits.Apply"/>: items are followed through a batch, never id text.</summary>
[TestFixture]
public class IdentityMapTests {
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static RailwayConfig Layout() => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2), new TurnoutConfig("t3", "sim", 3)],
        Routes = [
            new RouteConfig("A", [new RouteTurnout("t1", "thrown"), new RouteTurnout("t2", "normal")]),
            new RouteConfig("B", [new RouteTurnout("t3", "thrown")]),
            new RouteConfig("C", [new RouteTurnout("t2", "thrown")])
        ],
        Signals = [new MastConfig("m1", "sys", []), new MastConfig("m2", "sys", [])]
    };

    private static ConfigEdit Ren(ConfigKind k, string from, string to) => new ConfigEdit.Rename(k, from, to);
    private static ConfigEdit Rem(ConfigKind k, string id) => new ConfigEdit.Remove(k, id);

    private static IdentityMap Apply(RailwayConfig c, params ConfigEdit[] batch) => ConfigEdits.Apply(c, batch).Identity;

    [Test]
    public void Rename_MapsBothWays() {
        var map = Apply(Layout(), Ren(ConfigKind.Turnouts, "t1", "t9"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t9"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t9"), Is.EqualTo("t1"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t1"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t2"));
        });
    }

    [Test]
    public void RemoveThenAddSameId_IsNewItem() {
        var map = Apply(Layout(), Rem(ConfigKind.Turnouts, "t2"),
            new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "t2", "connection": "sim", "address": 7 }""")));

        Assert.Multiple(() => {
            Assert.That(map.OldId(ConfigKind.Turnouts, "t2"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.Null);
            Assert.That(map.OldId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t1"));
        });
    }

    [Test]
    public void SwapThroughSpare_FollowsItems() {
        var map = Apply(Layout(), Ren(ConfigKind.Turnouts, "t1", "tmp"), Ren(ConfigKind.Turnouts, "t2", "t1"),
            Ren(ConfigKind.Turnouts, "tmp", "t2"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t2"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t1"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t2"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t1"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "tmp"), Is.Null);
        });
    }

    [Test]
    public void P1_RemoveMiddle_RenameLastIntoItsPlace() {
        var map = Apply(Layout(), new ConfigEdit.Update(ConfigKind.Routes, "A", Json("""{ "id": "A", "turnouts": [] }""")),
            Rem(ConfigKind.Turnouts, "t2"), Ren(ConfigKind.Turnouts, "t3", "t2"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t1"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Turnouts, "t3"), Is.EqualTo("t2"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t3"));
            Assert.That(map.NewId(ConfigKind.Routes, "A"), Is.EqualTo("A"));
        });
    }

    [Test]
    public void P2_RemoveRoute_RenameAnotherIntoItsId() {
        var map = Apply(Layout(), Rem(ConfigKind.Routes, "A"), Ren(ConfigKind.Routes, "B", "A"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Routes, "A"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Routes, "B"), Is.EqualTo("A"));
            Assert.That(map.OldId(ConfigKind.Routes, "A"), Is.EqualTo("B"));
        });
    }

    [Test]
    public void P3_RemoveLast_RotateOthers() {
        // remove t3, then t1->t3, t2->t1, t3->t2: the old t1 and t2 swap; the old t3 is gone.
        var map = Apply(Layout(), Rem(ConfigKind.Turnouts, "t3"), Ren(ConfigKind.Turnouts, "t1", "t3"),
            Ren(ConfigKind.Turnouts, "t2", "t1"), Ren(ConfigKind.Turnouts, "t3", "t2"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t3"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t2"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t1"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t3"), Is.Null);
        });
    }

    [Test]
    public void P3_Variant_RenameIntoRemovedId() {
        // remove t3, then t1->t3, t2->t1: the old t3 is gone and the id t3 now belongs to the old t1.
        var map = Apply(Layout(), Rem(ConfigKind.Turnouts, "t3"), Ren(ConfigKind.Turnouts, "t1", "t3"),
            Ren(ConfigKind.Turnouts, "t2", "t1"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t3"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t3"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t1"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t3"), Is.EqualTo("t1"));
        });
    }

    [Test]
    public void P4_RemoveLast_SwapThroughTmp() {
        var map = Apply(Layout(), Rem(ConfigKind.Turnouts, "t3"), Ren(ConfigKind.Turnouts, "t1", "tmp"),
            Ren(ConfigKind.Turnouts, "t2", "t1"), Ren(ConfigKind.Turnouts, "tmp", "t2"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t2"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t1"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t3"), Is.Null);
            Assert.That(map.OldId(ConfigKind.Turnouts, "t3"), Is.Null);
        });
    }

    [Test]
    public void P5_Swap_RemoveOldT2sPoints_RenameT3IntoPlace() {
        var map = Apply(Layout(), Ren(ConfigKind.Turnouts, "t1", "tmp"), Ren(ConfigKind.Turnouts, "t2", "t1"),
            Ren(ConfigKind.Turnouts, "tmp", "t2"), Rem(ConfigKind.Turnouts, "t1"), Ren(ConfigKind.Turnouts, "t3", "t1"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t2"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Turnouts, "t3"), Is.EqualTo("t1"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t3"));
            Assert.That(map.OldId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t1"));
        });
    }

    [Test]
    public void P6_RemoveRoute_RotateOthers() {
        var map = Apply(Layout(), Rem(ConfigKind.Routes, "A"), Ren(ConfigKind.Routes, "B", "A"),
            Ren(ConfigKind.Routes, "C", "B"), Ren(ConfigKind.Routes, "A", "C"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Routes, "A"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Routes, "B"), Is.EqualTo("C"));
            Assert.That(map.NewId(ConfigKind.Routes, "C"), Is.EqualTo("B"));
            Assert.That(map.OldId(ConfigKind.Routes, "A"), Is.Null);
        });
    }

    [Test]
    public void M6_TurnoutAndMastMapsFollowItems_KindsDoNotMix() {
        var map = Apply(Layout(), Ren(ConfigKind.Turnouts, "t1", "tmp"), Ren(ConfigKind.Turnouts, "t2", "t1"),
            Ren(ConfigKind.Turnouts, "tmp", "t2"), Ren(ConfigKind.Signals, "m1", "mtmp"), Ren(ConfigKind.Signals, "m2", "m1"),
            Ren(ConfigKind.Signals, "mtmp", "m2"), Rem(ConfigKind.Turnouts, "t3"));

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t2"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "t3"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Signals, "m1"), Is.EqualTo("m2"));
            Assert.That(map.NewId(ConfigKind.Signals, "m2"), Is.EqualTo("m1"));
            Assert.That(map.NewId(ConfigKind.Signals, "t1"), Is.Null);
            Assert.That(map.NewId(ConfigKind.Routes, "A"), Is.EqualTo("A"));
        });
    }

    [Test]
    public void Update_KeepsIdentity() {
        var map = Apply(Layout(), new ConfigEdit.Update(ConfigKind.Turnouts, "t1", Json("""{ "id": "t1", "connection": "sim", "address": 9 }""")));

        Assert.That(map.NewId(ConfigKind.Turnouts, "t1"), Is.EqualTo("t1"));
    }

    [Test]
    public void Update_BodyIdDiffers_Refused() {
        var ex = Assert.Throws<ConfigEditException>(() => Apply(Layout(),
            new ConfigEdit.Update(ConfigKind.Turnouts, "t1", Json("""{ "id": "t9", "connection": "sim", "address": 1 }"""))));

        Assert.That(ex!.Message, Does.Contain("use rename to change an id"));
    }

    [Test]
    public void ConnectionIds_CaseInsensitive() {
        var same = Apply(Layout());
        var renamed = Apply(Layout(), Ren(ConfigKind.Connections, "SIM", "Other"));
        var removed = Apply(Layout(), Rem(ConfigKind.Connections, "Sim"));

        Assert.Multiple(() => {
            Assert.That(same.NewId(ConfigKind.Connections, "SIM"), Is.EqualTo("sim"));
            Assert.That(same.OldId(ConfigKind.Connections, "SIM"), Is.EqualTo("sim"));
            Assert.That(renamed.NewId(ConfigKind.Connections, "sim"), Is.EqualTo("Other"));
            Assert.That(renamed.OldId(ConfigKind.Connections, "OTHER"), Is.EqualTo("sim"));
            Assert.That(removed.NewId(ConfigKind.Connections, "SIM"), Is.Null);
            // other kinds stay case-sensitive
            Assert.That(same.NewId(ConfigKind.Turnouts, "T1"), Is.Null);
        });
    }

    [Test]
    public void Unchanged_MapsEveryIdToItself() {
        var c = Layout();
        var map = IdentityMap.Unchanged(c);

        Assert.Multiple(() => {
            Assert.That(map.NewId(ConfigKind.Turnouts, "t2"), Is.EqualTo("t2"));
            Assert.That(map.OldId(ConfigKind.Routes, "C"), Is.EqualTo("C"));
            Assert.That(map.NewId(ConfigKind.Connections, "SIM"), Is.EqualTo("sim"));
            Assert.That(map.NewId(ConfigKind.Turnouts, "zz"), Is.Null);
        });
    }
}
