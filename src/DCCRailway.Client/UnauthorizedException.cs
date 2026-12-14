namespace DCCRailway.Client;

/// <summary>
/// The server refused the token (it answered 401). An <see cref="InvalidOperationException"/>, as every other failure to reach
/// the server is, so a caller that does not care why still catches it; one that does (the web app, to ask for a token again)
/// catches this type. The message is worded for <c>dcc connect</c>.
/// </summary>
public sealed class UnauthorizedException : InvalidOperationException {
    public UnauthorizedException(string message) : base(message) { }

    public UnauthorizedException(string message, Exception? inner) : base(message, inner) { }
}
