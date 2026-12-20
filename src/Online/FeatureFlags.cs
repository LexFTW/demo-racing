namespace DemoRacing.Online;

/// <summary>
/// Features that are built but switched off. Flip one here (app and offline leagues) and, for the online
/// leagues, on the server too with its environment variable.
/// </summary>
public static class FeatureFlags
{
    /// <summary>
    /// «Cronómetro a ciegas» in the staff auctions: it has to be played before the first bid and it settles
    /// equal bids. Off: anyone bids straight away and equal bids go to the earlier one; the practice
    /// button in the menu is hidden too. Server: <c>FEATURE_BLIND_TIMER=1</c>.
    /// </summary>
    public static bool BlindTimer { get; set; } = false;
}
