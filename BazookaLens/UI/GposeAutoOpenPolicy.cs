namespace BazookaLens.UI;

internal enum GposeMiniBarAction
{
    None,
    OpenMiniBar,
    CloseMiniBar,
}

internal sealed class GposeAutoOpenPolicy
{
    private bool wasInGpose;
    private bool autoOpenedThisSession;

    public GposeAutoOpenPolicy(bool initialIsInGpose = false)
    {
        this.wasInGpose = initialIsInGpose;
    }

    public bool WasInGpose => this.wasInGpose;

    public bool AutoOpenedThisSession => this.autoOpenedThisSession;

    public GposeMiniBarAction Update(
        bool isInGpose,
        bool autoOpenEnabled,
        bool autoCloseEnabled,
        bool isMiniBarOpen,
        bool isMainWindowOpen)
    {
        var enteredGpose = !this.wasInGpose && isInGpose;
        var leftGpose = this.wasInGpose && !isInGpose;
        this.wasInGpose = isInGpose;

        if (enteredGpose)
        {
            if (autoOpenEnabled && !isMiniBarOpen && !isMainWindowOpen)
            {
                this.autoOpenedThisSession = true;
                return GposeMiniBarAction.OpenMiniBar;
            }

            this.autoOpenedThisSession = false;
            return GposeMiniBarAction.None;
        }

        if (leftGpose)
        {
            var shouldClose = this.autoOpenedThisSession && autoCloseEnabled && isMiniBarOpen;
            this.autoOpenedThisSession = false;
            return shouldClose ? GposeMiniBarAction.CloseMiniBar : GposeMiniBarAction.None;
        }

        if (isInGpose && !isMiniBarOpen)
            this.autoOpenedThisSession = false;

        return GposeMiniBarAction.None;
    }

    public void NotifyManualClose()
    {
        this.autoOpenedThisSession = false;
    }

    public void NotifyManualOpen()
    {
        this.autoOpenedThisSession = false;
    }
}
