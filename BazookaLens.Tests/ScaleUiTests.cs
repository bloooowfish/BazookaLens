using BazookaLens.UI.State;
using BazookaLens.Windows;

namespace BazookaLens.Tests;

public sealed class ScaleUiTests
{
    [Fact]
    public void ScaleControlsDoNotRenderApplyButton()
    {
        var source = ReadMainAndScaleSources();
        Assert.DoesNotContain("Apply##Scale", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsExposeExpandedPresetButtons()
    {
        var source = ReadScaleSectionSource();

        foreach (var preset in new[] { "\"1x\"", "\"1.5x\"", "\"2x\"", "\"2.5x\"", "\"3x\"" })
            Assert.Contains(preset, source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsHighlightActivePresetButtonWithSharedAccentTheme()
    {
        var source = ReadScaleSectionSource();

        Assert.Contains("var isActive = Math.Abs(configuration.Scale - scale) < 0.001;", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.PopStyleColor(3);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsDisablePresetsAboveMaxSafeScaleWithTooltip()
    {
        var source = ReadScaleSectionSource();

        Assert.Contains("CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale)", source, StringComparison.Ordinal);
        Assert.Contains("ImGuiHoveredFlags.AllowWhenDisabled", source, StringComparison.Ordinal);
        Assert.Contains("ResizeProbeService.MaxDeviceRouteDimension", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CustomScaleInputSubmitsOnEnterAndDeactivateAfterEdit()
    {
        var source = ReadScaleSectionSource();

        Assert.Contains("ImGuiInputTextFlags.EnterReturnsTrue", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.IsItemDeactivatedAfterEdit()", source, StringComparison.Ordinal);
        Assert.Contains("var commitDraft = submitted || ImGui.IsItemDeactivatedAfterEdit();", source, StringComparison.Ordinal);
        Assert.Contains("draftState.TryCommitScaleDraft(configuration, maxSafeScale, captureUiState);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ScaleControlsDisplayDynamicMaxSafeScale()
    {
        var source = ReadScaleSectionSource();

        Assert.Contains("Max = {CaptureDraftState.FormatScale(maxSafeScale)}x", source, StringComparison.Ordinal);
        Assert.Contains("CaptureScalePolicy.MaxScale", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ShootButtonUsesButtonCaptureGateDeviceLimitAndOnCloseResetsDraftState()
    {
        var mainSource = ReadMainWindowSource();
        var draftSource = ReadDraftStateSource();

        Assert.Contains("this.captureUiState.CanTriggerButtonCapture && !summary.ExceedsDeviceLimit", mainSource, StringComparison.Ordinal);
        Assert.Contains("summary.BlockingError is { } shootBlockingError", mainSource, StringComparison.Ordinal);
        Assert.Contains("public override void OnClose()", mainSource, StringComparison.Ordinal);
        Assert.Contains("this.focusTracker.ClearSource(TextInputFocusTracker.MainWindowSource);", mainSource, StringComparison.Ordinal);
        Assert.Contains("this.draftState.ResetMainWindowDraftsOnClose(this.configuration, this.captureUiState);", mainSource, StringComparison.Ordinal);
        Assert.Contains("captureUiState.HasInvalidScaleDraft = false;", draftSource, StringComparison.Ordinal);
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
        Assert.True(CaptureDraftState.TryParseScaleDraft(input, maxSafeScale, out var draftParsed, out _));
        Assert.Equal(expectedScale, draftParsed, precision: 6);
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

    [Fact]
    public void Phase4SizeProfileTimerAndTemplateUiControlsAreWired()
    {
        var scaleSource = ReadScaleSectionSource();
        Assert.Contains("SizeModeScale", scaleSource, StringComparison.Ordinal);
        Assert.Contains("SizeModeTarget", scaleSource, StringComparison.Ordinal);
        Assert.Contains("##TargetLongEdge", scaleSource, StringComparison.Ordinal);
        Assert.Contains("TargetCapNotice", scaleSource, StringComparison.Ordinal);

        var mainSource = ReadMainWindowSource();
        var regionSource = ReadRepoFile("BazookaLens", "Windows", "Sections", "RegionAndGuidesSectionRenderer.cs");
        Assert.Contains("##MainProfileCombo", mainSource, StringComparison.Ordinal);
        Assert.Contains("ProfileSave", mainSource, StringComparison.Ordinal);
        Assert.Contains("ProfileNew", mainSource, StringComparison.Ordinal);
        Assert.Contains("ProfileDelete", mainSource, StringComparison.Ordinal);
        Assert.Contains("##MainCountdownTimer", regionSource, StringComparison.Ordinal);
        Assert.Contains("countdownController", mainSource, StringComparison.Ordinal);

        var miniSource = ReadRepoFile("BazookaLens", "Windows", "MiniViewfinderWindow.cs");
        Assert.Contains("Cancel##MiniCountdownCancel", miniSource, StringComparison.Ordinal);
        Assert.Contains("MiniBarDisplayMode.Countdown", miniSource, StringComparison.Ordinal);
        Assert.Contains("##MiniProfileCombo", miniSource, StringComparison.Ordinal);
        Assert.Contains("thumbnailProvider", miniSource, StringComparison.Ordinal);

        var settingsSource = ReadRepoFile("BazookaLens", "Windows", "Sections", "SettingsSectionsRenderer.cs");
        Assert.Contains("SettingsDateSubfolder", settingsSource, StringComparison.Ordinal);
        Assert.Contains("##SettingsFileNameTemplate", settingsSource, StringComparison.Ordinal);
        Assert.Contains("SettingsEmbedMetadata", settingsSource, StringComparison.Ordinal);
        Assert.Contains("SettingsSaveRawCopy", settingsSource, StringComparison.Ordinal);
        Assert.Contains("CapturePathTemplate.RenderPreview", settingsSource, StringComparison.Ordinal);
    }

    private static string ReadMainAndScaleSources() => ReadMainWindowSource() + "\n" + ReadScaleSectionSource();

    private static string ReadMainWindowSource() => ReadRepoFile("BazookaLens", "Windows", "BazookaLensWindow.cs");

    private static string ReadScaleSectionSource() => ReadRepoFile("BazookaLens", "Windows", "Sections", "ScaleSectionRenderer.cs");

    private static string ReadDraftStateSource() => ReadRepoFile("BazookaLens", "UI", "State", "CaptureDraftState.cs");

    private static string ReadRepoFile(params string[] segments)
    {
        var parts = new string[segments.Length + 5];
        parts[0] = AppContext.BaseDirectory;
        parts[1] = "..";
        parts[2] = "..";
        parts[3] = "..";
        parts[4] = "..";
        Array.Copy(segments, 0, parts, 5, segments.Length);
        return File.ReadAllText(Path.GetFullPath(Path.Combine(parts)));
    }
}
