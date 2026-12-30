using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.State;
using BazookaLens.Windows;
using BazookaLens.Windows.Sections;

namespace BazookaLens.Tests;

public sealed class RegionUiTests
{
    [Fact]
    public void FrameControlsUseSegmentedFullRegionButtonsAndKeepOverlayAndPreviewClickable()
    {
        var source = ReadRegionSectionSource();
        var fullIndex = source.IndexOf("Full##FrameModeFull", StringComparison.Ordinal);
        var regionIndex = source.IndexOf("Region##FrameModeRegion", StringComparison.Ordinal);
        var editOverlayIndex = source.IndexOf("Edit Overlay##EditOverlay", StringComparison.Ordinal);
        var previewToggleIndex = source.IndexOf("Preview##FramingPreview", StringComparison.Ordinal);
        var beginDisabledIndex = source.IndexOf("ImGui.BeginDisabled(!configuration.RegionEnabled)", StringComparison.Ordinal);

        Assert.True(fullIndex >= 0);
        Assert.True(regionIndex > fullIndex);
        Assert.True(editOverlayIndex > regionIndex);
        Assert.True(previewToggleIndex > editOverlayIndex);
        Assert.True(beginDisabledIndex > previewToggleIndex);
        Assert.Contains("framingPreviewOverlayWindow.IsOpen = !framingPreviewOverlayWindow.IsOpen;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RegionControlsProvideCompactAspectDropdownFlipLockCollapsibleExactPositionAndAll8GuideModes()
    {
        var source = ReadRegionSectionSource();

        Assert.Contains("DrawAspectCombo(", source, StringComparison.Ordinal);
        Assert.Contains("FlipRegionAspect", source, StringComparison.Ordinal);
        Assert.Contains("LockRegionAspect", source, StringComparison.Ordinal);
        Assert.Contains("Center##Region", source, StringComparison.Ordinal);
        Assert.Contains("Reset 75%##Region", source, StringComparison.Ordinal);
        Assert.Contains("Exact position (X / Y / W / H)###ExactPosition", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.InputInt(\"X##RegionX\", ref x, 0, 0, \"%d\", ImGuiInputTextFlags.EnterReturnsTrue)", source, StringComparison.Ordinal);
        Assert.Contains("draftState.CommitRegionDraft(configuration, viewportWidth, viewportHeight);", source, StringComparison.Ordinal);
        Assert.Contains("GoldenSpiralFlip", source, StringComparison.Ordinal);

        Assert.Equal(8, RegionAndGuidesSectionRenderer.GuideModeLabels.Length);
        Assert.Equal(
            [
                "None",
                "Rule of Thirds",
                "Center Cross",
                "Grid",
                "Golden Ratio",
                "Diagonals",
                "Golden Spiral",
                "Circle Safe Area",
            ],
            RegionAndGuidesSectionRenderer.GuideModeLabels);
    }

    [Fact]
    public void EditOverlayUsesSharedActivationPolicyToPreserveSavedRegion()
    {
        var source = ReadRegionSectionSource();
        var methodIndex = source.IndexOf("internal static void EnableRegionForEditing(", StringComparison.Ordinal);

        Assert.True(methodIndex >= 0);
        var methodSnippet = source.Substring(methodIndex, Math.Min(450, source.Length - methodIndex));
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
        Assert.Equal(savedRegion, CaptureDraftState.ResolveRegionForActivation(savedRegion, false, 1920, 1080));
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

    private static string ReadRegionSectionSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "BazookaLens",
            "Windows",
            "Sections",
            "RegionAndGuidesSectionRenderer.cs"));
        return File.ReadAllText(path);
    }
}
