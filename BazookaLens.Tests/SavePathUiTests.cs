namespace BazookaLens.Tests;

public sealed class SavePathUiTests
{
    [Fact]
    public void SavePathControlsDoNotRenderSeparateApplyButton()
    {
        Assert.DoesNotContain("Apply##SavePath", ReadSettingsSectionSource(), StringComparison.Ordinal);
        Assert.DoesNotContain("Apply##SavePath", ReadMainWindowSource(), StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindowIsSingleViewWithFixedHeaderScrollableBodyAndFixedFooter()
    {
        var mainSource = ReadMainWindowSource();
        var footerSource = ReadFooterSectionSource();

        Assert.DoesNotContain("BeginTabBar", mainSource, StringComparison.Ordinal);
        Assert.Contains("ImGui.BeginChild(\"##MainBody\"", mainSource, StringComparison.Ordinal);
        Assert.Contains("BazookaLensTheme.FooterHeight", mainSource, StringComparison.Ordinal);
        Assert.Contains("LastCaptureFooterRenderer.Draw(", mainSource, StringComparison.Ordinal);
        Assert.Contains("ImGui.BeginChild(\"##LastCaptureFooter\"", footerSource, StringComparison.Ordinal);
        Assert.Contains("\"LastOpen\"", footerSource, StringComparison.Ordinal);
        Assert.Contains("\"LastCopy\"", footerSource, StringComparison.Ordinal);
        Assert.Contains("\"LastShareJpg\"", footerSource, StringComparison.Ordinal);
        Assert.Contains("\"LastFolder\"", footerSource, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsWindowOwnsFileDialogSavePathFormatKeepGameUiGuidesFeedbackAndDiagnostics()
    {
        var settingsWindowSource = ReadSettingsWindowSource();
        var settingsSectionsSource = ReadSettingsSectionSource();

        Assert.Contains("ImGui.BeginTabBar(\"##SettingsTabs\")", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Output##SettingsTabOutput", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Capture & Guides##SettingsTabCapture", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Feedback & Bar##SettingsTabFeedback", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Diagnostics##SettingsTabDiagnostics", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("FileDialogManager", settingsWindowSource, StringComparison.Ordinal);
        Assert.Contains("OpenFolderDialog", settingsWindowSource, StringComparison.Ordinal);
        Assert.Contains("FontAwesomeIcon.FolderOpen", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Use Default##SavePath", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Revert##SavePath", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("if (draftState.SavePathError is not null)", settingsSectionsSource, StringComparison.Ordinal);
        Assert.True(
            settingsSectionsSource.IndexOf("DrawSavePathControls(", StringComparison.Ordinal) <
            settingsSectionsSource.IndexOf("DrawFormatControls(", StringComparison.Ordinal));
        Assert.Contains("Image Format##SettingsFormat", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Keep game UI##SettingsKeepGameUi", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("other open Dalamud plugin windows", settingsSectionsSource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Additional wait frames##SettingsExtraWait", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Last focus:", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Toast position##SettingsToastPosition", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("Auto-open Mini Bar when entering GPose", settingsSectionsSource, StringComparison.Ordinal);
    }

    private static string ReadMainWindowSource() => ReadRepoFile("BazookaLens", "Windows", "BazookaLensWindow.cs");

    private static string ReadFooterSectionSource() => ReadRepoFile("BazookaLens", "Windows", "Sections", "LastCaptureFooterRenderer.cs");

    private static string ReadSettingsWindowSource() => ReadRepoFile("BazookaLens", "Windows", "SettingsWindow.cs");

    private static string ReadSettingsSectionSource() => ReadRepoFile("BazookaLens", "Windows", "Sections", "SettingsSectionsRenderer.cs");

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
