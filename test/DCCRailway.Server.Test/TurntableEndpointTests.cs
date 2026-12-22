using System.Net;
using System.Net.Http.Json;
using DCCRailway.Client;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary><c>POST /api/turntables/{id}/turn</c> on the demo layout's turntable "tt" (sim, bays 1–8; bay 2 is accessory 301 thrown).</summary>
[TestFixture]
public class TurntableEndpointTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Test]
    public async Task Turning_answers_200_and_the_snapshot_follows() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsJsonAsync("/api/turntables/tt/turn", new TurnBody(2), ApiJson.Options);

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reply.Content.ReadAsStringAsync());
        Assert.That(await reply.Content.ReadFromJsonAsync<TurnReply>(ApiJson.Options), Is.EqualTo(new TurnReply("tt", 2)));
        var deadline = DateTime.UtcNow + Wait;
        int? bay = null;
        while (DateTime.UtcNow < deadline && bay != 2) {
            var snapshot = await server.Http.GetFromJsonAsync<RailwaySnapshot>("/api/state", ApiJson.Options);
            bay = snapshot!.Turntables!.Single(t => t.Id == "tt").Bay;
            if (bay != 2) await Task.Delay(50);
        }
        Assert.That(bay, Is.EqualTo(2));
    }

    [Test]
    public async Task An_unknown_turntable_is_404() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsJsonAsync("/api/turntables/nope/turn", new TurnBody(1), ApiJson.Options);

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task An_unknown_bay_is_400_and_says_why() {
        await using var server = await ServerFixture.StartAsync();

        var reply = await server.Http.PostAsJsonAsync("/api/turntables/tt/turn", new TurnBody(9), ApiJson.Options);

        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var problem = await reply.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.That(problem.GetProperty("errors")[0].GetString(), Is.EqualTo("bay 9 is not one of turntable 'tt''s bays"));
    }

    [Test]
    public async Task The_client_turns_it() {
        await using var server = await ServerFixture.StartAsync();
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(Wait);

        await client.TurnTurntableAsync("tt", 3, CancellationToken.None).WaitAsync(Wait);
        var deadline = DateTime.UtcNow + Wait;
        while (DateTime.UtcNow < deadline && client.Snapshot().Turntables!.Single().Bay != 3) await Task.Delay(20);
        Assert.That(client.Snapshot().Turntables!.Single().Bay, Is.EqualTo(3), "the client's mirror follows TurntableChanged");

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => client.TurnTurntableAsync("tt", 9, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("bay 9 is not one of turntable 'tt''s bays"));
    }
}
