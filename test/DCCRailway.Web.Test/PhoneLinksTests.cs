using DCCRailway.Web.State;

namespace DCCRailway.Web.Test;

/// <summary>A "Connect a phone" link: the address, with its token after <c>#</c>; and its QR code.</summary>
[TestFixture]
public class PhoneLinksTests {
    [Test]
    public void A_link_carries_the_token_after_the_hash_escaped() {
        Assert.That(PhoneLinks.Link("http://h:8081/", "a b"), Is.EqualTo("http://h:8081/#token=a%20b"));
        Assert.That(PhoneLinks.Link("http://h:8081/", null), Is.EqualTo("http://h:8081/"));
    }

    [Test]
    public void The_code_is_an_svg_that_scales() {
        var svg = PhoneLinks.Svg("http://192.168.1.20:8081/#token=tt");

        Assert.That(svg, Does.StartWith("<svg").Or.Contains("<svg"));
        Assert.That(svg, Does.Contain("viewBox"));
        Assert.That(PhoneLinks.Svg("http://192.168.1.20:8081/#token=tt"), Is.EqualTo(svg), "the same link gives the same code");
        Assert.That(PhoneLinks.Svg("http://192.168.1.20:8081/"), Is.Not.EqualTo(svg));
    }
}
