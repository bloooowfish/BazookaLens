namespace BazookaLens.Tests;

public sealed class RegionUiTests
{
    [Fact]
    public void RegionControlsUseCheckboxInsteadOfModeButtons()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("ImGui.Checkbox(\"Use Region", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ImGui.Button(\"Full Frame", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ImGui.Button(\"Use Region", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RegionControlsDimInactiveEditableAreaAndKeepOverlayAndPreviewClickable()
    {
        var source = ReadMainWindowSource();
        var editOverlayIndex = source.IndexOf("Edit Overlay", StringComparison.Ordinal);
        var previewToggleIndex = source.IndexOf("Preview##FramingPreview", StringComparison.Ordinal);
        var beginDisabledIndex = source.IndexOf("ImGui.BeginDisabled(!this.configuration.RegionEnabled)", StringComparison.Ordinal);

        Assert.True(editOverlayIndex >= 0);
        Assert.True(previewToggleIndex > editOverlayIndex);
        Assert.True(beginDisabledIndex > previewToggleIndex);
        Assert.Contains("RegionActiveTextColor", source, StringComparison.Ordinal);
        Assert.Contains("RegionInactiveTextColor", source, StringComparison.Ordinal);
        Assert.Contains("this.framingPreviewOverlayWindow.IsOpen = !this.framingPreviewOverlayWindow.IsOpen;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RegionControlsProvideAspectPresetsQuickActionsAndDeferredNumericCommit()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("RegionAspectPreset.Presets", source, StringComparison.Ordinal);
        Assert.Contains("RegionAspectPreset.ApplyOrFlip", source, StringComparison.Ordinal);
        Assert.Contains("Center##Region", source, StringComparison.Ordinal);
        Assert.Contains("Reset 75%##Region", source, StringComparison.Ordinal);
        Assert.Contains("Overlay Guides", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.InputInt(\"X##RegionX\", ref this.regionDraftX, 0, 0, \"%d\", ImGuiInputTextFlags.EnterReturnsTrue)", source, StringComparison.Ordinal);
        Assert.Contains("this.CommitRegionDraft(viewportWidth, viewportHeight);", source, StringComparison.Ordinal);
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
