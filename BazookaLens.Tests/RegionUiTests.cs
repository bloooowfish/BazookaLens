using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.Windows;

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

    [Fact]
    public void EditOverlayUsesSharedActivationPolicyToPreserveSavedRegion()
    {
        var source = ReadMainWindowSource();
        var methodIndex = source.IndexOf("private void EnableRegionForEditingFromViewport()", StringComparison.Ordinal);

        Assert.True(methodIndex >= 0);
        var methodSnippet = source.Substring(methodIndex, Math.Min(350, source.Length - methodIndex));
        Assert.Contains("ResolveRegionForActivation(", methodSnippet, StringComparison.Ordinal);
        Assert.DoesNotContain("RegionSelectionDefaults.CreateCenteredRegion(", methodSnippet, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveRegionForActivationPreservesSavedRegionWhenRegionWasDisabled()
    {
        var savedRegion = new CaptureRegion(240, 120, 800, 900);

        var resolved = BazookaLensWindow.ResolveRegionForActivation(
            savedRegion,
            regionCurrentlyEnabled: false,
            viewportWidth: 1920,
            viewportHeight: 1080);

        Assert.Equal(savedRegion, resolved);
    }

    [Fact]
    public void ResolveRegionForActivationClampsOutOfBoundsSavedRegionWhenRegionWasDisabled()
    {
        var savedRegion = new CaptureRegion(1800, 900, 800, 600);

        var resolved = BazookaLensWindow.ResolveRegionForActivation(
            savedRegion,
            regionCurrentlyEnabled: false,
            viewportWidth: 1920,
            viewportHeight: 1080);

        Assert.Equal(new CaptureRegion(1120, 480, 800, 600), resolved);
    }

    [Fact]
    public void ResolveRegionForActivationCreatesCenteredRegionWhenDisabledAndNullOrFull()
    {
        var expectedCentered = RegionSelectionDefaults.CreateCenteredRegion(1920, 1080);

        var fromNull = BazookaLensWindow.ResolveRegionForActivation(
            existingRegion: null,
            regionCurrentlyEnabled: false,
            viewportWidth: 1920,
            viewportHeight: 1080);
        var fromFull = BazookaLensWindow.ResolveRegionForActivation(
            existingRegion: CaptureRegion.Full(1920, 1080),
            regionCurrentlyEnabled: false,
            viewportWidth: 1920,
            viewportHeight: 1080);

        Assert.Equal(expectedCentered, fromNull);
        Assert.Equal(expectedCentered, fromFull);
    }

    [Fact]
    public void ResolveRegionForActivationPreservesExplicitFullRegionWhenAlreadyEnabled()
    {
        var fullFrame = CaptureRegion.Full(1920, 1080);

        var resolved = BazookaLensWindow.ResolveRegionForActivation(
            existingRegion: fullFrame,
            regionCurrentlyEnabled: true,
            viewportWidth: 1920,
            viewportHeight: 1080);

        Assert.Equal(fullFrame, resolved);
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
