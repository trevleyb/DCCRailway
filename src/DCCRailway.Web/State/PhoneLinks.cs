using QRCoder;

namespace DCCRailway.Web.State;

/// <summary>
/// The links a "Connect a phone" code opens, and the codes themselves. A token goes after <c>#</c>, which a browser never sends to
/// the server (so it stays out of the server's log); the app takes it from there (<see cref="AddressToken"/>).
/// </summary>
public static class PhoneLinks {
    /// <summary><paramref name="baseUrl"/>, with <c>#token=</c> and the token (escaped) when there is one.</summary>
    public static string Link(string baseUrl, string? token) =>
        string.IsNullOrEmpty(token) ? baseUrl : baseUrl + "#token=" + Uri.EscapeDataString(token);

    /// <summary>
    /// <paramref name="link"/> as a QR code: SVG markup (error correction M, quiet zone drawn, black on white, sized by its viewBox so
    /// CSS sets its size). The same link always gives the same markup.
    /// </summary>
    public static string Svg(string link) {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(8, "#000000", "#ffffff", true, SvgQRCode.SizingMode.ViewBoxAttribute);
    }
}
