using System.Reflection;
using BazookaLens.UI;
using Dalamud.Interface;

namespace BazookaLens.Tests;

public sealed class UiBuilderVisibilityPolicyTests
{
    [Fact]
    public void ApplyDisablesDalamudGposeUiHide()
    {
        var uiBuilder = UiBuilderSpy.Create(out var spy);

        UiBuilderVisibilityPolicy.Apply(uiBuilder);

        Assert.True(spy.DisableGposeUiHide);
        Assert.False(spy.DisableUserUiHide);
    }

    [Fact]
    public void EnterCaptureFeedbackVisibilityScopeTogglesAndRestoresDisableUserUiHideIdempotently()
    {
        var uiBuilder = UiBuilderSpy.Create(out var spy);
        Assert.False(spy.DisableUserUiHide);

        using (var scope = UiBuilderVisibilityPolicy.EnterCaptureFeedbackVisibilityScope(uiBuilder))
        {
            Assert.True(spy.DisableUserUiHide);
            scope.Dispose();
            Assert.False(spy.DisableUserUiHide);
        }

        Assert.False(spy.DisableUserUiHide);

        spy.DisableUserUiHide = true;
        using (UiBuilderVisibilityPolicy.EnterCaptureFeedbackVisibilityScope(uiBuilder))
        {
            Assert.True(spy.DisableUserUiHide);
        }

        Assert.True(spy.DisableUserUiHide);
    }

    private class UiBuilderSpy : DispatchProxy
    {
        public bool DisableGposeUiHide { get; private set; }
        public bool DisableUserUiHide { get; set; }

        public static IUiBuilder Create(out UiBuilderSpy spy)
        {
            var uiBuilder = Create<IUiBuilder, UiBuilderSpy>();
            spy = (UiBuilderSpy)(object)uiBuilder;
            return uiBuilder;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "set_DisableGposeUiHide")
            {
                this.DisableGposeUiHide = args is [{ } value] && (bool)value;
                return null;
            }

            if (targetMethod?.Name == "set_DisableUserUiHide")
            {
                this.DisableUserUiHide = args is [{ } value] && (bool)value;
                return null;
            }

            if (targetMethod?.Name == "get_DisableUserUiHide")
            {
                return this.DisableUserUiHide;
            }

            var returnType = targetMethod?.ReturnType;
            if (returnType is null || returnType == typeof(void))
            {
                return null;
            }

            return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
        }
    }
}
