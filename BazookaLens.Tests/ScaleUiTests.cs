using BazookaLens.Windows;

namespace BazookaLens.Tests;

public sealed class ScaleUiTests
{
    [Fact]
    public void ScaleControlsDoNotRenderApplyButton()
    {
        Assert.DoesNotContain("Apply##Scale", ReadMainWindowSource(), StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsExposeExpandedPresetButtons()
    {
        var source = ReadMainWindowSource();

        foreach (var preset in new[] { "\"1x\"", "\"1.5x\"", "\"2x\"", "\"2.5x\"", "\"3x\"" })
            Assert.Contains(preset, source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsHighlightActivePresetButton()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("var isActive = Math.Abs(this.configuration.Scale - scale) < 0.001;", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.PushStyleColor(ImGuiCol.Button, ActiveButtonColor);", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.PopStyleColor(3);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsDisablePresetsAboveMaxSafeScaleWithTooltip()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale)", source, StringComparison.Ordinal);
        Assert.Contains("ImGuiHoveredFlags.AllowWhenDisabled", source, StringComparison.Ordinal);
        Assert.Contains("ResizeProbeService.MaxDeviceRouteDimension", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomScaleInputSubmitsOnEnter()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("ImGuiInputTextFlags.EnterReturnsTrue", source, StringComparison.Ordinal);
        Assert.Contains("var commitDraft = submitted ||", source, StringComparison.Ordinal);
        Assert.Contains("this.ApplyScaleDraft(maxSafeScale);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomScaleInputCommitsWhenFocusLeavesAfterEdit()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("ImGui.IsItemDeactivatedAfterEdit()", source, StringComparison.Ordinal);
        Assert.Contains("var commitDraft = submitted || ImGui.IsItemDeactivatedAfterEdit();", source, StringComparison.Ordinal);
        Assert.Contains("if (commitDraft)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsDisplayDynamicMaxSafeScale()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("Max = {FormatScale(maxSafeScale)}", source, StringComparison.Ordinal);
        Assert.Contains("CaptureScalePolicy.MaxScale", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ShootButtonUsesButtonCaptureGateDeviceLimitAndOnCloseResetsDraftState()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("this.captureUiState.CanTriggerButtonCapture && !summary.ExceedsDeviceLimit", source, StringComparison.Ordinal);
        Assert.Contains("summary.BlockingError is { } blockingError", source, StringComparison.Ordinal);
        Assert.Contains("public override void OnClose()", source, StringComparison.Ordinal);
        Assert.Contains("this.captureUiState.HasInvalidScaleDraft = false;", source, StringComparison.Ordinal);
        Assert.Contains("this.captureUiState.IsTextInputActive = false;", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2.13", 2.13, 2.13)]
    [InlineData("2.00", 2.13, 2.00)]
    [InlineData("1.00", 2.13, 1.00)]
    [InlineData("1.00", 0.71, 1.00)]
    [InlineData("4.00", 4.00, 4.00)]
    [InlineData("0.50", 2.13, 0.50)]
    public void TryParseScaleDraftAcceptsScalesWithinSafeLimit(string input, double maxSafeScale, double expectedScale)
    {
        var ok = BazookaLensWindow.TryParseScaleDraft(input, maxSafeScale, out var parsed, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(expectedScale, parsed, precision: 6);
    }

    [Theory]
    [InlineData("2.14", 2.13, "2.13x")]
    [InlineData("2.50", 2.13, "8192")]
    [InlineData("3.21", 3.20, "3.20x")]
    [InlineData("4.01", 4.00, "4.00")]
    [InlineData("1.234", 4.00, "two decimal")]
    [InlineData("abc", 4.00, "number")]
    public void TryParseScaleDraftRejectsInvalidOrUnsafeScales(string input, double maxSafeScale, string expectedErrorFragment)
    {
        var ok = BazookaLensWindow.TryParseScaleDraft(input, maxSafeScale, out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
        Assert.Contains(expectedErrorFragment, error, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadMainWindowSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "BazookaLens",
            "Windows",
            "BazookaLensWindow.cs"));
        return File.ReadAllText(path);
    }
}
