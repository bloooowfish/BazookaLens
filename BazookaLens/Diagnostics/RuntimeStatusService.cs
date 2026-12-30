using System;
using System.Globalization;
using System.IO;
using System.Text;

using BazookaLens.Capture;

namespace BazookaLens.Diagnostics;

internal sealed class RuntimeStatusService
{
    public string BuildStatusText()
    {
        PluginServices.Log.Debug("Building Bazooka Lens runtime status snapshot.");

        var config = GameConfigSnapshot.Capture(PluginServices.GameConfig);
        var render = RenderResolutionSnapshot.Capture();

        var sb = new StringBuilder();
        sb.AppendLine("Bazooka Lens runtime status");
        sb.AppendLine($"TimestampLocal={DateTimeOffset.Now:O}");
        sb.AppendLine($"TimestampUtc={DateTimeOffset.UtcNow:O}");
        sb.Append(config.ToLogBlock());
        sb.Append(render.ToLogBlock());
        return sb.ToString();
    }

    public string BuildDiagnosticsSummary(
        int viewportWidth,
        int viewportHeight,
        ReShadeDiagnosticsSnapshot reShade,
        Configuration configuration)
    {
        return BuildRedactedDiagnosticReport(
            viewportWidth,
            viewportHeight,
            reShade,
            configuration,
            runtimeStatusBlock: null,
            pluginVersion: null);
    }

    public string BuildRedactedDiagnosticReport(
        int viewportWidth,
        int viewportHeight,
        ReShadeDiagnosticsSnapshot reShade,
        Configuration configuration,
        string? pluginVersion = null)
    {
        string? runtimeBlock = null;
        try
        {
            runtimeBlock = this.BuildStatusText();
        }
        catch (Exception ex)
        {
            runtimeBlock = $"RuntimeStatusUnavailable={ex.GetType().Name}: {ex.Message}";
        }

        return BuildRedactedDiagnosticReport(
            viewportWidth,
            viewportHeight,
            reShade,
            configuration,
            runtimeBlock,
            pluginVersion);
    }

    internal static string BuildRedactedDiagnosticReport(
        int viewportWidth,
        int viewportHeight,
        ReShadeDiagnosticsSnapshot reShade,
        Configuration configuration,
        string? runtimeStatusBlock,
        string? pluginVersion = null,
        string? userProfilePath = null,
        string? userName = null)
    {
        var vw = Math.Max(1, viewportWidth);
        var vh = Math.Max(1, viewportHeight);
        var maxSafeScale = CaptureScalePolicy.ComputeMaxSafeScale(vw, vh);

        var sb = new StringBuilder();
        sb.AppendLine("Bazooka Lens Diagnostic Report");
        if (!string.IsNullOrWhiteSpace(pluginVersion))
            sb.AppendLine($"PluginVersion={pluginVersion}");
        sb.AppendLine($"TimestampUtc={DateTimeOffset.UtcNow:O}");
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Viewport={vw}x{vh}, MaxSafeScale={maxSafeScale:0.00}x (DeviceCap={ResizeProbeService.MaxDeviceRouteDimension}px)"));
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"CaptureConfig=Scale:{configuration.Scale:0.00}x, Format:{configuration.ImageFormat}, JpegQuality:{configuration.JpegQuality}, ShareMaxEdge:{configuration.ShareJpgMaxEdge}, AutoCopy:{configuration.AutoCopyFileOnCapture}, RegionEnabled:{configuration.RegionEnabled}"));
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"ReShadePolicy=WaitPolicy:{configuration.WaitPolicy}, ExtraWaitFrames:{configuration.ExtraWaitFrames}"));
        sb.AppendLine($"SaveDirectory={configuration.SaveDirectory ?? "<default>"}");
        sb.AppendLine($"ReShadeUiStatus={reShade.UiStatus.ShortLabel} ({reShade.UiStatus.Mode})");
        sb.AppendLine($"ReShadeBridgeActive={reShade.BridgeActive}, RuntimeDetected={reShade.RuntimeDetected}, RuntimeApiSupported={reShade.DofRuntimeApiSupported}");
        sb.AppendLine($"ReShadeRuntimeVersion={reShade.RuntimeVersion ?? "<unknown>"}");
        sb.AppendLine($"ReShadeEffectsEnabled={reShade.EffectsEnabled?.ToString() ?? "<unknown>"}");
        sb.AppendLine($"ReShadeActiveDof={reShade.ActiveDofName ?? "<none>"}");
        sb.AppendLine($"ReShadeEnabledTechniqueCount={reShade.EnabledTechniqueCount?.ToString(CultureInfo.InvariantCulture) ?? "<unknown>"}");
        sb.AppendLine($"ReShadeLastFocus={reShade.LastMeasuredFocus?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "<none>"}");
        sb.AppendLine($"ReShadePreset={FormatPresetNameForReport(reShade.PresetPath)}");

        if (!string.IsNullOrWhiteSpace(runtimeStatusBlock))
        {
            sb.AppendLine("--- Runtime Status ---");
            sb.AppendLine(runtimeStatusBlock.TrimEnd());
        }

        return DiagnosticReportRedactor.Redact(sb.ToString(), userProfilePath, userName);
    }

    private static string FormatPresetNameForReport(string? presetPath)
    {
        if (string.IsNullOrWhiteSpace(presetPath))
            return "<none>";

        var trimmed = presetPath.Trim();
        var fileName = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(fileName) ? trimmed : $"{fileName} ({trimmed})";
    }
}
