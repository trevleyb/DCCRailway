using Bunit;
using DCCRailway.Web.State;
using DCCRailway.Web.Test.Fakes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DCCRailway.Web.Test;

/// <summary>A token in the link (<c>#token=</c>, from a "Connect a phone" code) is kept, then taken off the address.</summary>
[TestFixture]
public class AddressTokenTests {
    private BunitContext _ctx = null!;
    private NavigationManager _nav = null!;
    private FakeTokenStore _tokens = null!;

    [SetUp]
    public void SetUp() {
        _ctx = new BunitContext();
        _nav = _ctx.Services.GetRequiredService<NavigationManager>();
        _tokens = new FakeTokenStore();
    }

    [TearDown]
    public async Task TearDown() => await _ctx.DisposeAsync();

    [Test]
    public async Task A_token_in_the_fragment_is_kept_and_taken_off_the_address() {
        _nav.NavigateTo("throttle#token=a%2Bb");

        var taken = await AddressToken.TakeAsync(_nav, _tokens);

        Assert.That(taken, Is.True);
        Assert.That(_tokens.Token, Is.EqualTo("a+b"));
        Assert.That(_nav.Uri, Is.EqualTo(_nav.BaseUri + "throttle"));
    }

    [Test]
    public async Task The_link_token_replaces_a_stored_one() {
        _tokens.Token = "old";
        _nav.NavigateTo("#token=new");

        await AddressToken.TakeAsync(_nav, _tokens);

        Assert.That(_tokens.Token, Is.EqualTo("new"));
        Assert.That(_nav.Uri, Is.EqualTo(_nav.BaseUri));
    }

    [TestCase("status#token=")]
    [TestCase("status#other=1")]
    [TestCase("status")]
    public async Task No_fragment_or_an_empty_token_changes_nothing(string address) {
        _tokens.Token = "kept";
        _nav.NavigateTo(address);

        var taken = await AddressToken.TakeAsync(_nav, _tokens);

        Assert.That(taken, Is.False);
        Assert.That(_tokens.Token, Is.EqualTo("kept"));
        Assert.That(_nav.Uri, Is.EqualTo(_nav.BaseUri + address));
    }
}
