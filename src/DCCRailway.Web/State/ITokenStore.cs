namespace DCCRailway.Web.State;

/// <summary>Where the access token is kept between visits (the browser's local storage, in the app).</summary>
public interface ITokenStore {
    /// <summary>The token kept, or null when there is none.</summary>
    ValueTask<string?> GetAsync();

    /// <summary>Keeps <paramref name="token"/>; null forgets it.</summary>
    ValueTask SetAsync(string? token);
}
