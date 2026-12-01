namespace BazookaLens.Tests;

public sealed class SavePathUiTests
{
    [Fact]
    public void SavePathControlsDoNotRenderSeparateApplyButton()
    {
        Assert.DoesNotContain("Apply##SavePath", ReadMainWindowSource(), StringComparison.Ordinal);
    }

    [Fact]
    public void SavePathControlsUseFolderIconDialogAndErrorRecovery()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("FontAwesomeIcon.FolderOpen", source, StringComparison.Ordinal);
        Assert.Contains("OpenFolderDialog", source, StringComparison.Ordinal);
        Assert.Contains("Use Default##SavePath", source, StringComparison.Ordinal);
        Assert.Contains("Revert##SavePath", source, StringComparison.Ordinal);
        Assert.Contains("if (this.savePathError is not null)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatControlsAreRenderedAfterSavePathInsideSettingsTab()
    {
        var source = ReadMainWindowSource();

        Assert.Contains("ImGui.BeginTabBar(\"BazookaLensTabs\")", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.BeginTabItem(\"Capture\")", source, StringComparison.Ordinal);
        Assert.Contains("ImGui.BeginTabItem(\"Settings\")", source, StringComparison.Ordinal);
        Assert.Contains("this.DrawFormatControls();", source, StringComparison.Ordinal);
        Assert.True(
            source.IndexOf("this.DrawSavePathControls(ref textInputActive);", StringComparison.Ordinal) <
            source.IndexOf("this.DrawFormatControls();", StringComparison.Ordinal));
        Assert.Contains("Image Format", source, StringComparison.Ordinal);
        Assert.Contains("Additional wait frames", source, StringComparison.Ordinal);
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
