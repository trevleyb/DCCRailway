using System.Text.Json;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Server.Test;

/// <summary>The snapshot carries the layout's own styles, and leaves them out when it has none.</summary>
[TestFixture]
public class StylesSnapshotTests {
    [Test]
    public async Task The_snapshot_carries_them() {
        await using var server = await ServerFixture.StartAsync();
        var none = RailwaySnapshots.Of(server.Store).Config.Styles;

        var style = new StyleConfig("club", "Club", "#7A3EC8", "#F4F1FA");
        var result = await server.Store.EditAsync([new ConfigEdit.Add(ConfigKind.Styles, JsonSerializer.SerializeToElement(style, ApiJson.Options))], default);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(none, Is.Null);
            Assert.That(RailwaySnapshots.Of(server.Store).Config.Styles, Is.EqualTo(new[] { style }));
        });
    }
}
