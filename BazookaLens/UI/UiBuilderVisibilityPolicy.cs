using System;
using Dalamud.Interface;

namespace BazookaLens.UI;

internal static class UiBuilderVisibilityPolicy
{
    public static void Apply(IUiBuilder uiBuilder)
    {
        ArgumentNullException.ThrowIfNull(uiBuilder);
        // Bazooka Lens is primarily controlled inside GPose, so Dalamud's automatic GPose UI hide must not suppress it.
        uiBuilder.DisableGposeUiHide = true;
    }

    public static IDisposable EnterCaptureFeedbackVisibilityScope(IUiBuilder uiBuilder)
    {
        ArgumentNullException.ThrowIfNull(uiBuilder);
        return new CaptureFeedbackVisibilityScope(uiBuilder);
    }

    private sealed class CaptureFeedbackVisibilityScope : IDisposable
    {
        private readonly IUiBuilder uiBuilder;
        private readonly bool previousDisableUserUiHide;
        private bool disposed;

        public CaptureFeedbackVisibilityScope(IUiBuilder uiBuilder)
        {
            this.uiBuilder = uiBuilder;
            this.previousDisableUserUiHide = uiBuilder.DisableUserUiHide;
            uiBuilder.DisableUserUiHide = true;
        }

        public void Dispose()
        {
            if (this.disposed)
                return;

            this.uiBuilder.DisableUserUiHide = this.previousDisableUserUiHide;
            this.disposed = true;
        }
    }
}
