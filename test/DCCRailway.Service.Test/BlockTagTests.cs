using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>A train tag on a block: set by hand, held while the service runs, kept through a rename and lost with the block.</summary>
[TestFixture]
public class BlockTagTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private string _folder = "";

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-block-tags-").FullName;
        var abcd = ConfigLoader.Load(FixturePath);
        foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(Path.Combine(_folder, name), content);
        Directory.CreateDirectory(Path.Combine(_folder, ConfigKinds.RulesFolder));
        foreach (var book in abcd.RuleBooks) {
            File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), Path.Combine(_folder, ConfigKinds.RulesFolder, Path.GetFileName(book)));
        }
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private Task<ConfigStore> Open() => ConfigStore.OpenAsync(_folder, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);

    [Test]
    public async Task A_tag_is_set_trimmed_and_cleared() {
        await using var store = await Open();
        var service = store.Service;

        Assert.That(await service.SetBlockTagAsync("B", "  4472 ", CancellationToken.None), Is.EqualTo("4472"));
        Assert.That(service.State.BlockTag("B"), Is.EqualTo("4472"));

        Assert.That(await service.SetBlockTagAsync("B", "   ", CancellationToken.None), Is.Null);
        Assert.That(service.State.BlockTag("B"), Is.Null);

        await service.SetBlockTagAsync("B", "60163", CancellationToken.None);
        Assert.That(await service.SetBlockTagAsync("B", null, CancellationToken.None), Is.Null);
        Assert.That(service.State.BlockTag("B"), Is.Null);
    }

    [Test]
    public async Task Setting_a_tag_raises_BlockTagChanged() {
        await using var store = await Open();
        var seen = new List<BlockTagChanged>();
        store.Service.EventRaised += (_, e) => {
            if (e is BlockTagChanged t) lock (seen) seen.Add(t);
        };

        await store.Service.SetBlockTagAsync("C", "Flyer", CancellationToken.None);
        await store.Service.SetBlockTagAsync("C", "", CancellationToken.None);

        lock (seen) Assert.That(seen.Select(e => (e.BlockId, e.Tag)), Is.EqualTo(new[] { ("C", (string?)"Flyer"), ("C", (string?)null) }));
    }

    [Test]
    public async Task A_tag_over_12_characters_is_refused() {
        await using var store = await Open();

        Assert.That(() => store.Service.SetBlockTagAsync("B", "Flying Scotsman", CancellationToken.None),
            Throws.InstanceOf<FormatException>().With.Message.EqualTo("tag must be at most 12 characters"));
        Assert.That(await store.Service.SetBlockTagAsync("B", " 123456789012 ", CancellationToken.None), Is.EqualTo("123456789012"), "12 after trimming is fine");
    }

    [Test]
    public async Task An_unknown_block_is_refused() {
        await using var store = await Open();

        Assert.That(() => store.Service.SetBlockTagAsync("Z", "1", CancellationToken.None),
            Throws.InstanceOf<UnknownEntityException>().With.Message.EqualTo("no block called 'Z'"));
    }

    [Test]
    public async Task A_renamed_block_keeps_its_tag() {
        await using var store = await Open();
        await store.Service.SetBlockTagAsync("B", "4472", CancellationToken.None);

        var result = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Blocks, "B", "B1")], CancellationToken.None).WaitAsync(Wait);

        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        Assert.That(store.Service.State.BlockTag("B1"), Is.EqualTo("4472"));
        Assert.That(store.Service.State.BlockTag("B"), Is.Null);
    }

    [Test]
    public async Task A_removed_block_loses_its_tag() {
        await using var store = await Open();
        var addF = new ConfigEdit.Add(ConfigKind.Blocks, System.Text.Json.JsonSerializer.SerializeToElement(new BlockConfig("F", []), ApiJson.Options));
        Applied(await store.EditAsync([addF], CancellationToken.None).WaitAsync(Wait));
        await store.Service.SetBlockTagAsync("F", "4472", CancellationToken.None);

        Applied(await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Blocks, "F")], CancellationToken.None).WaitAsync(Wait));
        Assert.That(store.Service.State.BlockTag("F"), Is.Null);

        Applied(await store.EditAsync([addF], CancellationToken.None).WaitAsync(Wait));
        Assert.That(store.Service.State.BlockTag("F"), Is.Null, "a new block given the old id starts with no tag");
    }

    private static void Applied(EditResult r) => Assert.That(r.Applied, Is.True, string.Join("; ", r.Errors));

    [Test]
    public async Task The_snapshot_carries_the_tag() {
        await using var store = await Open();
        await store.Service.SetBlockTagAsync("B", "4472", CancellationToken.None);

        var blocks = RailwaySnapshots.Of(store).Blocks;

        Assert.That(blocks.Single(b => b.Id == "B").Tag, Is.EqualTo("4472"));
        Assert.That(blocks.Single(b => b.Id == "A").Tag, Is.Null);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(blocks.Single(b => b.Id == "A"), ApiJson.Options), Does.Not.Contain("tag"));
    }
}
