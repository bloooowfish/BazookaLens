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
        Assert.Contains("###SettingsTabOutput", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("###SettingsTabCapture", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("###SettingsTabFeedback", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("###SettingsTabDiagnostics", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("##SettingsLanguage", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("FileDialogManager", settingsWindowSource, StringComparison.Ordinal);
        Assert.Contains("OpenFolderDialog", settingsWindowSource, StringComparison.Ordinal);
        Assert.Contains("FontAwesomeIcon.FolderOpen", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.save_folder.use_default", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.save_folder.revert", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("if (draftState.SavePathError is not null)", settingsSectionsSource, StringComparison.Ordinal);
        Assert.True(
            settingsSectionsSource.IndexOf("DrawSavePathControls(", StringComparison.Ordinal) <
            settingsSectionsSource.IndexOf("DrawFormatControls(", StringComparison.Ordinal));
        Assert.Contains("settings.format.label", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.behavior.keep_ui", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.behavior.keep_ui_note", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.diag.extra_wait_label", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.diag.key_focus", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.feedback.toast_pos", settingsSectionsSource, StringComparison.Ordinal);
        Assert.Contains("settings.minibar.auto_open", settingsSectionsSource, StringComparison.Ordinal);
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
