namespace DemoRacing.Online;

/// <summary>
/// Which game can talk to which server. <see cref="Protocol"/> goes up whenever the online game changes in a
/// way an older app can't follow (new routes, frames, rules both sides must share): the server turns away
/// apps on another protocol, and they have to update before playing online. Builds (the APK's number, set
/// by the release workflow) only tell the app a newer one is out.
/// </summary>
public static class GameVersion
{
    /// <summary>Bump with every change the online game can't mix with older apps.</summary>
    public const int Protocol = 11;

    /// <summary>The header each request carries its protocol in (the WebSocket too).</summary>
    public const string Header = "X-Game-Protocol";

    /// <summary>Error name the server answers an app on another protocol with.</summary>
    public const string UpgradeRequired = "UpgradeRequired";
}

/// <summary>GET /version: the server's protocol and the latest published app.</summary>
public sealed class VersionResponse
{
    public int Protocol { get; set; }
    /// <summary>The newest app published (0 = none known).</summary>
    public int LatestBuild { get; set; }
    public string? LatestName { get; set; }
    /// <summary>Where to download it (the APK).</summary>
    public string? ApkUrl { get; set; }
    /// <summary>What's new (the release notes).</summary>
    public string? Notes { get; set; }
}
