using BazookaLens.Capture;
using BazookaLens.Diagnostics;

namespace BazookaLens.Tests;

public sealed class DiagnosticReportRedactorTests
{
    [Fact]
    public void RedactsUserProfilePathCaseInsensitivelyWithBackslashAndForwardSlash()
    {
        const string input =
            "SaveDirectory=C:\\Users\\Alice\\Pictures\\FFXIV\n" +
            "Lower=c:\\users\\alice\\Documents\\shots\n" +
            "Slash=C:/Users/Alice/AppData/Roaming/XIVLauncher";

        var redacted = DiagnosticReportRedactor.Redact(input, @"C:\Users\Alice", "Alice");

        Assert.DoesNotContain("Alice", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SaveDirectory=<USER>\\Pictures\\FFXIV", redacted, StringComparison.Ordinal);
        Assert.Contains("Lower=<USER>\\Documents\\shots", redacted, StringComparison.Ordinal);
        Assert.Contains("Slash=<USER>/AppData/Roaming/XIVLauncher", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactsUserProfileWithSpacesAndArbitraryUsersPaths()
    {
        const string input =
            "Profile=C:\\Users\\Jane Doe\\Documents\\My Games\n" +
            "OtherDrive=D:\\Users\\Bob\\ReShade\\preset.ini\n" +
            "Relative=\\Users\\Charlie\\Desktop\\shot.png";

        var redacted = DiagnosticReportRedactor.Redact(input, @"C:\Users\Jane Doe", "Jane Doe");

        Assert.DoesNotContain("Jane Doe", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bob", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Charlie", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Profile=<USER>\\Documents\\My Games", redacted, StringComparison.Ordinal);
        Assert.Contains("OtherDrive=<USER>\\ReShade\\preset.ini", redacted, StringComparison.Ordinal);
        Assert.Contains("Relative=<USER>\\Desktop\\shot.png", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void PreservesNonUserPathsAndIsIdempotent()
    {
        const string input = @"Preset=C:\Program Files (x86)\SquareEnix\FFXIV\game\reshade-presets\Studio.ini";

        var first = DiagnosticReportRedactor.Redact(input, @"C:\Users\Alice", "Alice");
        var second = DiagnosticReportRedactor.Redact(first, @"C:\Users\Alice", "Alice");

        Assert.Equal(input, first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void HandlesNullOrEmptyInputsSafely()
    {
        Assert.Equal(string.Empty, DiagnosticReportRedactor.Redact(string.Empty, @"C:\Users\Alice", "Alice"));
        Assert.Equal("hello", DiagnosticReportRedactor.Redact("hello", string.Empty, string.Empty));
    }

    [Fact]
    public void BuildRedactedDiagnosticReportIncludesLiveStateAndRedactsSensitivePaths()
    {
        var config = new Configuration
        {
            Scale = 2.0,
            ImageFormat = CaptureImageFormat.Jpeg,
            JpegQuality = 95,
            ShareJpgMaxEdge = 4096,
            AutoCopyFileOnCapture = true,
            WaitPolicy = ReShadeWaitPolicy.Fast,
            ExtraWaitFrames = 12,
            SaveDirectory = @"C:\Users\SecretPlayer\Pictures\FFXIV",
        };
        var uiStatus = new ReShadeUiStatus(
            ReShadeUiMode.PostEffectsDofActive,
            "ReShade: ADOF",
            "Active ADOF");
        var reShade = new ReShadeDiagnosticsSnapshot(
            BridgeActive: true,
            RuntimeDetected: true,
            DofRuntimeApiSupported: true,
            RuntimeVersion: "6.6.2",
            PresetPath: @"C:\Users\SecretPlayer\Presets\Portrait.ini",
            ActiveDofName: "ADOF",
            EffectsEnabled: true,
            EnabledTechniqueCount: 5,
            LastMeasuredFocus: 0.4321f,
            UiStatus: uiStatus);

        var report = RuntimeStatusService.BuildRedactedDiagnosticReport(
            viewportWidth: 3840,
            viewportHeight: 2160,
            reShade,
            config,
            runtimeStatusBlock: "ConfigPath=C:\\Users\\SecretPlayer\\AppData\\Roaming\\XIVLauncher",
            pluginVersion: "7.58.2.0",
            userProfilePath: @"C:\Users\SecretPlayer",
            userName: "SecretPlayer");

        Assert.DoesNotContain("SecretPlayer", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PluginVersion=7.58.2.0", report, StringComparison.Ordinal);
        Assert.Contains("Viewport=3840x2160, MaxSafeScale=2.13x", report, StringComparison.Ordinal);
        Assert.Contains("ReShadeUiStatus=ReShade: ADOF (PostEffectsDofActive)", report, StringComparison.Ordinal);
        Assert.Contains("ReShadeRuntimeVersion=6.6.2", report, StringComparison.Ordinal);
        Assert.Contains("ReShadeActiveDof=ADOF", report, StringComparison.Ordinal);
        Assert.Contains("ReShadeEnabledTechniqueCount=5", report, StringComparison.Ordinal);
        Assert.Contains("ReShadeLastFocus=0.4321", report, StringComparison.Ordinal);
        Assert.Contains("SaveDirectory=<USER>\\Pictures\\FFXIV", report, StringComparison.Ordinal);
        Assert.Contains("Portrait.ini (<USER>\\Presets\\Portrait.ini)", report, StringComparison.Ordinal);
        Assert.Contains("ConfigPath=<USER>\\AppData\\Roaming\\XIVLauncher", report, StringComparison.Ordinal);
    }
}
