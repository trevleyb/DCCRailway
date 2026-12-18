using System.Net;
using System.Text.Json;
using DCCRailway.Client;
using DCCRailway.Service.Api;

namespace DCCRailway.Server.Test;

/// <summary>The addresses a phone could reach: what the server listens on, never loopback, and <c>GET /api/server/addresses</c>.</summary>
[TestFixture]
public class ServerAddressesTests {
    private static readonly IPAddress[] Machine = [IPAddress.Parse("127.0.0.1"), IPAddress.Parse("192.168.1.20"), IPAddress.Parse("10.0.0.5"), IPAddress.Parse("fe80::1")];

    [TestCase("http://0.0.0.0:8080")]
    [TestCase("http://*:8080")]
    [TestCase("http://+:8080")]
    [TestCase("http://[::]:8080")]
    public void A_wildcard_listener_is_offered_on_every_non_loopback_IPv4_address(string listening) {
        Assert.That(ServerAddresses.Reachable([listening], Machine), Is.EqualTo(new[] { "http://192.168.1.20:8080/", "http://10.0.0.5:8080/" }));
    }

    [Test]
    public void A_listener_on_one_address_is_offered_as_is() {
        Assert.That(ServerAddresses.Reachable(["http://192.168.1.20:8080"], Machine), Is.EqualTo(new[] { "http://192.168.1.20:8080/" }));
    }

    [TestCase("http://127.0.0.1:8080")]
    [TestCase("http://localhost:8080")]
    [TestCase("http://[::1]:8080")]
    public void A_loopback_listener_is_never_offered(string listening) {
        Assert.That(ServerAddresses.Reachable([listening], Machine), Is.Empty);
    }

    [Test]
    public void Duplicates_are_given_once_in_the_order_found() {
        Assert.That(ServerAddresses.Reachable(["http://192.168.1.20:8080", "http://0.0.0.0:8080", "http://10.0.0.5:8080"], Machine),
            Is.EqualTo(new[] { "http://192.168.1.20:8080/", "http://10.0.0.5:8080/" }));
    }

    [Test]
    public async Task Addresses_need_the_token() {
        await using var server = await ServerFixture.StartAsync("t");

        Assert.That((await server.Http.GetAsync("/api/server/addresses")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Addresses_answer_app_throttle_and_the_throttle_token() {
        await using var server = await ServerFixture.StartAsync("t", throttle: true, throttleToken: "tt");

        var reply = await server.HttpWithToken("t").GetAsync("/api/server/addresses");
        var text = await reply.Content.ReadAsStringAsync();
        Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
        var addresses = JsonSerializer.Deserialize<ServerAddressesReply>(text, ApiJson.Options)!;

        Assert.That(addresses.ThrottleToken, Is.EqualTo("tt"));
        Assert.That(addresses.App, Is.Empty, "the fixture listens on 127.0.0.1 only");
        Assert.That(addresses.Throttle, Is.Empty);
        Assert.That(addresses.ThrottlePort, Is.True, "a throttle port listens, if only on this computer");
    }

    [Test]
    public async Task Addresses_say_when_there_is_no_throttle_port() {
        await using var server = await ServerFixture.StartAsync("t");

        var reply = await server.HttpWithToken("t").GetAsync("/api/server/addresses");
        var addresses = JsonSerializer.Deserialize<ServerAddressesReply>(await reply.Content.ReadAsStringAsync(), ApiJson.Options)!;

        Assert.That((addresses.Throttle, addresses.ThrottlePort, addresses.ThrottleToken), Is.EqualTo((Array.Empty<string>(), false, (string?)null))
            .Using<(IReadOnlyList<string>, bool, string?)>((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2 == b.Item2 && a.Item3 == b.Item3));
    }

    [Test]
    public async Task The_client_reads_the_addresses() {
        await using var server = await ServerFixture.StartAsync(throttle: true);
        await using var client = await RailwayApiClient.ConnectAsync(server.BaseAddress, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var addresses = await ((IRailwayServer)client).ServerAddressesAsync(CancellationToken.None);

        Assert.That(addresses.App, Is.Empty);
        Assert.That(addresses.Throttle, Is.Empty);
        Assert.That(addresses.ThrottleToken, Is.Null);
    }
}
