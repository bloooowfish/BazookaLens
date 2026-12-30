using System;
using System.Globalization;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;

namespace BazookaLens.Windows.Sections;

internal static class ScaleSectionRenderer
{
    public const int CustomScaleInputLength = 16;
    private const float LogicalCustomScaleInputWidth = 88f;
    private const float LogicalTargetEdgeInputWidth = 96f;

    public static readonly (string Label, double Scale)[] ScalePresets =
    [
        ("1x", 1.0),
        ("1.5x", 1.5),
        ("2x", 2.0),
        ("2.5x", 2.5),
        ("3x", 3.0),
    ];

    public static void Draw(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float uiScale,
        ref bool textInputActive,
        CaptureOutputSummary? summary = null)
    {
        DrawSectionHeader("SIZE");

        DrawSizeModeToggle(configuration, captureUiState, draftState);

        if (configuration.SizeMode == CaptureSizeMode.TargetLongEdge)
        {
            DrawTargetLongEdgeControls(
                configuration,
                draftState,
                viewportWidth,
                viewportHeight,
                maxSafeScale,
                uiScale,
                ref textInputActive,
                summary);
            return;
        }

        DrawScaleControls(
            configuration,
            captureUiState,
            draftState,
            viewportWidth,
            viewportHeight,
            maxSafeScale,
            uiScale,
            ref textInputActive);
    }

    private static void DrawSizeModeToggle(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureDraftState draftState)
    {
        var isScaleMode = configuration.SizeMode == CaptureSizeMode.Scale;
        if (DrawModeButton("Scale##SizeModeScale", isScaleMode) && !isScaleMode)
        {
            configuration.SizeMode = CaptureSizeMode.Scale;
            configuration.Save();
            draftState.SyncScaleFromConfiguration(configuration.Scale, captureUiState);
        }

        ImGui.SameLine();
        var isTargetMode = configuration.SizeMode == CaptureSizeMode.TargetLongEdge;
        if (DrawModeButton("Target Long Edge##SizeModeTarget", isTargetMode) && !isTargetMode)
        {
            configuration.SizeMode = CaptureSizeMode.TargetLongEdge;
            configuration.Save();
            draftState.SyncTargetLongEdgeFromConfiguration(configuration.TargetLongEdge);
            captureUiState.HasInvalidScaleDraft = false;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Specify desired output long edge in pixels (e.g. 3840, 5120, 7680); scale is solved automatically.");
    }

    private static void DrawScaleControls(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float uiScale,
        ref bool textInputActive)
    {
        for (var i = 0; i < ScalePresets.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine();

            DrawScalePreset(
                configuration,
                captureUiState,
                draftState,
                ScalePresets[i].Label,
                ScalePresets[i].Scale,
                viewportWidth,
                viewportHeight,
                maxSafeScale);
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Custom");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(LogicalCustomScaleInputWidth, uiScale));
        var scaleText = draftState.CustomScaleText;
        var submitted = ImGui.InputText(
            "##CustomScale",
            ref scaleText,
            CustomScaleInputLength,
            ImGuiInputTextFlags.EnterReturnsTrue);
        draftState.CustomScaleText = scaleText;

        var edited = ImGui.IsItemEdited();
        var commitDraft = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            draftState.ValidateScaleDraft(maxSafeScale, captureUiState);
        else
            draftState.RevalidateScaleDraftIfError(maxSafeScale, captureUiState);

        if (commitDraft)
            draftState.TryCommitScaleDraft(configuration, maxSafeScale, captureUiState);

        ImGui.SameLine();
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            string.Create(
                CultureInfo.InvariantCulture,
                $"x  (Max = {CaptureDraftState.FormatScale(maxSafeScale)}x @ {ResizeProbeService.MaxDeviceRouteDimension}px)"));
        if (maxSafeScale < CaptureScalePolicy.MaxScale && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                $"Limited by the {ResizeProbeService.MaxDeviceRouteDimension}px per-axis device cap on {viewportWidth}x{viewportHeight} (global max: {CaptureDraftState.FormatScale(CaptureScalePolicy.MaxScale)}x).");
        }

        if (draftState.ScaleError is { } scaleError)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.ErrorText);
            ImGui.TextWrapped(scaleError);
            ImGui.PopStyleColor();
        }
    }

    private static void DrawTargetLongEdgeControls(
        Configuration configuration,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float uiScale,
        ref bool textInputActive,
        CaptureOutputSummary? summary)
    {
        draftState.SyncTargetLongEdgeIfClean(configuration);

        for (var i = 0; i < TargetResolutionSolver.Presets.Length; i++)
        {
            if (i > 0)
                ImGui.SameLine();

            var (label, edge) = TargetResolutionSolver.Presets[i];
            var isActive = configuration.TargetLongEdge == edge;
            if (DrawModeButton($"{label}px##TargetEdge_{edge}", isActive))
            {
                configuration.TargetLongEdge = edge;
                configuration.Save();
                draftState.SyncTargetLongEdgeFromConfiguration(edge);
            }
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Long edge");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(LogicalTargetEdgeInputWidth, uiScale));
        var targetEdge = draftState.TargetLongEdgeDraft;
        var submitted = ImGui.InputInt(
            "##TargetLongEdge",
            ref targetEdge,
            0,
            0,
            "%d",
            ImGuiInputTextFlags.EnterReturnsTrue);
        draftState.TargetLongEdgeDraft = targetEdge;

        var edited = ImGui.IsItemEdited();
        var commit = submitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        if (edited)
            draftState.MarkTargetLongEdgeEdited();

        if (commit)
            draftState.CommitTargetLongEdgeDraft(configuration);

        var solved = TargetResolutionSolver.Solve(
            viewportWidth,
            viewportHeight,
            configuration.RegionEnabled,
            configuration.Region,
            configuration.TargetLongEdge);
        var effectiveScale = summary?.Scale ?? solved.EffectiveScale;

        ImGui.SameLine();
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            string.Create(
                CultureInfo.InvariantCulture,
                $"px  -> {CaptureDraftState.FormatScale(effectiveScale)}x (Max {CaptureDraftState.FormatScale(maxSafeScale)}x)"));
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                $"Range: {TargetResolutionSolver.MinTargetLongEdge}..{TargetResolutionSolver.MaxTargetLongEdge}px. Solved from active {(configuration.RegionEnabled ? "region" : "viewport")} long edge ({solved.SourceLongEdge}px).");
        }

        var capNotice = summary?.TargetCapNotice ?? solved.CapNotice;
        if (capNotice is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.WarningText);
            ImGui.TextWrapped(capNotice);
            ImGui.PopStyleColor();
        }
    }

    private static bool DrawModeButton(string label, bool isActive)
    {
        if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
        }

        var clicked = ImGui.Button(label);

        if (isActive)
            ImGui.PopStyleColor(3);

        return clicked;
    }

    private static void DrawScalePreset(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureDraftState draftState,
        string label,
        double scale,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale)
    {
        var isDisabled = Math.Abs(scale - 1.0) > double.Epsilon && CaptureScalePolicy.ExceedsSafeScale(scale, maxSafeScale);
        var isActive = Math.Abs(configuration.Scale - scale) < 0.001;
        if (isDisabled)
            ImGui.BeginDisabled();

        if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
        }

        var clicked = ImGui.Button($"{label}##ScalePreset_{label}");

        if (isActive)
            ImGui.PopStyleColor(3);

        if (isDisabled)
            ImGui.EndDisabled();

        if (isDisabled && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(
                $"Exceeds {ResizeProbeService.MaxDeviceRouteDimension}px limit on {viewportWidth}x{viewportHeight}. Max: {CaptureDraftState.FormatScale(maxSafeScale)}x");
        }

        if (clicked)
        {
            configuration.Scale = scale;
            configuration.Save();
            draftState.SyncScaleFromConfiguration(scale, captureUiState);
        }
    }

    internal static void DrawSectionHeader(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(BazookaLensTheme.SectionTitleText, title);
    }
}
