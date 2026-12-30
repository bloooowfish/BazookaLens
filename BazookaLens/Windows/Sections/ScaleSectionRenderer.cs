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
        ref bool textInputActive)
    {
        DrawSectionHeader("SIZE");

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
