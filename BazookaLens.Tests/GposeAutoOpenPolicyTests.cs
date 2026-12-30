using BazookaLens.UI;

namespace BazookaLens.Tests;

public sealed class GposeAutoOpenPolicyTests
{
    [Fact]
    public void SeededAlreadyInGposeDoesNotOpenMiniBar()
    {
        var policy = new GposeAutoOpenPolicy(initialIsInGpose: true);

        var action = policy.Update(
            isInGpose: true,
            autoOpenEnabled: true,
            autoCloseEnabled: true,
            isMiniBarOpen: false,
            isMainWindowOpen: false);

        Assert.Equal(GposeMiniBarAction.None, action);
        Assert.False(policy.AutoOpenedThisSession);
    }

    [Fact]
    public void OpensOnRisingEdgeWhenEnabledAndNoWindowOpenThenClosesOnLeave()
    {
        var policy = new GposeAutoOpenPolicy(initialIsInGpose: false);

        Assert.Equal(
            GposeMiniBarAction.None,
            policy.Update(false, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: false, isMainWindowOpen: false));

        // Entering GPose (false -> true) opens Mini Bar.
        Assert.Equal(
            GposeMiniBarAction.OpenMiniBar,
            policy.Update(true, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: false, isMainWindowOpen: false));
        Assert.True(policy.AutoOpenedThisSession);

        // Staying in GPose produces no repeated open.
        Assert.Equal(
            GposeMiniBarAction.None,
            policy.Update(true, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: true, isMainWindowOpen: false));

        // Leaving GPose (true -> false) closes Mini Bar because it was auto-opened this session.
        Assert.Equal(
            GposeMiniBarAction.CloseMiniBar,
            policy.Update(false, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: true, isMainWindowOpen: false));
        Assert.False(policy.AutoOpenedThisSession);
    }

    [Fact]
    public void DoesNotAutoOpenWhenOptOutOrMainOrMiniAlreadyOpen()
    {
        var optOutPolicy = new GposeAutoOpenPolicy(false);
        Assert.Equal(
            GposeMiniBarAction.None,
            optOutPolicy.Update(true, autoOpenEnabled: false, autoCloseEnabled: true, isMiniBarOpen: false, isMainWindowOpen: false));

        var mainOpenPolicy = new GposeAutoOpenPolicy(false);
        Assert.Equal(
            GposeMiniBarAction.None,
            mainOpenPolicy.Update(true, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: false, isMainWindowOpen: true));

        var miniAlreadyOpenPolicy = new GposeAutoOpenPolicy(false);
        Assert.Equal(
            GposeMiniBarAction.None,
            miniAlreadyOpenPolicy.Update(true, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: true, isMainWindowOpen: false));
        // Leaving GPose must NOT close a mini bar that was manually open beforehand.
        Assert.Equal(
            GposeMiniBarAction.None,
            miniAlreadyOpenPolicy.Update(false, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: true, isMainWindowOpen: false));
    }

    [Fact]
    public void RespectsManualCloseDuringGposeAndAutoCloseDisabled()
    {
        var manualClosePolicy = new GposeAutoOpenPolicy(false);
        Assert.Equal(
            GposeMiniBarAction.OpenMiniBar,
            manualClosePolicy.Update(true, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: false, isMainWindowOpen: false));

        // User closes mini bar manually while still in GPose.
        manualClosePolicy.NotifyManualClose();
        Assert.Equal(
            GposeMiniBarAction.None,
            manualClosePolicy.Update(true, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: false, isMainWindowOpen: false));
        Assert.False(manualClosePolicy.AutoOpenedThisSession);

        // Even if user reopens manually later, leaving GPose should NOT auto-close it.
        Assert.Equal(
            GposeMiniBarAction.None,
            manualClosePolicy.Update(false, autoOpenEnabled: true, autoCloseEnabled: true, isMiniBarOpen: true, isMainWindowOpen: false));

        // Auto-close disabled keeps bar open on GPose exit.
        var keepOpenPolicy = new GposeAutoOpenPolicy(false);
        Assert.Equal(
            GposeMiniBarAction.OpenMiniBar,
            keepOpenPolicy.Update(true, autoOpenEnabled: true, autoCloseEnabled: false, isMiniBarOpen: false, isMainWindowOpen: false));
        Assert.Equal(
            GposeMiniBarAction.None,
            keepOpenPolicy.Update(false, autoOpenEnabled: true, autoCloseEnabled: false, isMiniBarOpen: true, isMainWindowOpen: false));
    }
}
