using System;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;

namespace BazookaLens.Windows.Sections;

internal static class ScaleSectionRenderer
{
    public const int CustomScaleInputLength = 16;
    private const float LogicalCustomScaleInputWidth = 64f;
    private const float LogicalTargetEdgeInputWidth = 76f;
    private const float LogicalModeButtonWidth = 26f;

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
        var card = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));

        var modeButtonWidth = BazookaLensTheme.Scaled(LogicalModeButtonWidth, uiScale);
        var spacingX = ImGui.GetStyle().ItemSpacing.X;

        DrawSizeModeToggle(configuration, captureUiState, draftState, modeButtonWidth);
        ImGui.SameLine();

        var remainingPresetWidth = MathF.Max(60f, card.InnerWidth - modeButtonWidth - spacingX);

        if (configuration.SizeMode == CaptureSizeMode.TargetLongEdge)
        {
            DrawTargetLongEdgeControls(
                configuration,
                draftState,
                viewportWidth,
                viewportHeight,
                maxSafeScale,
                remainingPresetWidth,
                card.InnerRight,
                uiScale,
                ref textInputActive,
                summary);
        }
        else
        {
            DrawScaleControls(
                configuration,
                captureUiState,
                draftState,
                viewportWidth,
                viewportHeight,
                maxSafeScale,
                remainingPresetWidth,
                card.InnerRight,
                uiScale,
                ref textInputActive);
        }

        BazookaLensTheme.EndSurfaceCard(in card);
    }

    private static void DrawSizeModeToggle(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureDraftState draftState,
        float buttonWidth)
    {
        var isScaleMode = configuration.SizeMode == CaptureSizeMode.Scale;
        var label = isScaleMode ? "S##SizeModeScale" : "T##SizeModeTarget";
        ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.SectionTitleText);
        var clicked = ImGui.Button(label, new Vector2(buttonWidth, 0f));
        ImGui.PopStyleColor();

        if (clicked)
        {
            if (isScaleMode)
            {
                configuration.SizeMode = CaptureSizeMode.TargetLongEdge;
                configuration.Save();
                draftState.SyncTargetLongEdgeFromConfiguration(configuration.TargetLongEdge);
                captureUiState.HasInvalidScaleDraft = false;
            }
            else
            {
                configuration.SizeMode = CaptureSizeMode.Scale;
                configuration.Save();
                draftState.SyncScaleFromConfiguration(configuration.Scale, captureUiState);
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(isScaleMode
                ? Loc.T("size.mode.scale_tooltip")
                : Loc.T("size.mode.target_tooltip"));
        }
    }

    private static void DrawScaleControls(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight,
        double maxSafeScale,
        float presetRowWidth,
        float cardInnerRight,
        float uiScale,
        ref bool textInputActive)
    {
        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        var presetWidth = MathF.Max(
            BazookaLensTheme.Scaled(34f, uiScale),
            (presetRowWidth - (spacingX * (ScalePresets.Length - 1))) / ScalePresets.Length);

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
                presetWidth,
                viewportWidth,
                viewportHeight,
                maxSafeScale);
        }

        // Row 2: compact Custom input on left + screen-aligned Max safe scale inside card padding.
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

        var rowScreenY = ImGui.GetItemRectMin().Y;
        var rowHeight = ImGui.GetItemRectSize().Y;

        if (edited)
            draftState.ValidateScaleDraft(maxSafeScale, captureUiState);
        else
            draftState.RevalidateScaleDraftIfError(maxSafeScale, captureUiState);

        if (commitDraft)
            draftState.TryCommitScaleDraft(configuration, maxSafeScale, captureUiState);

        ImGui.SameLine(0f, BazookaLensTheme.Scaled(4f, uiScale));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, "x");

        var maxLabel = Loc.Tf("size.max_scale", CaptureDraftState.FormatScale(maxSafeScale));
        var maxLabelSize = ImGui.CalcTextSize(maxLabel);
        var maxScreenX = cardInnerRight - maxLabelSize.X;
        if (maxScreenX > ImGui.GetItemRectMax().X + spacingX)
        {
            var textY = rowScreenY + ((rowHeight - maxLabelSize.Y) * 0.5f);
            ImGui.SetCursorScreenPos(new Vector2(maxScreenX, textY));
            ImGui.TextColored(BazookaLensTheme.MutedText, maxLabel);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetItemRectMin().X, rowScreenY));
            ImGui.Dummy(new Vector2(maxLabelSize.X, rowHeight));
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.Tf(
                    "size.max_scale_tooltip",
                    ResizeProbeService.MaxDeviceRouteDimension,
                    viewportWidth,
                    viewportHeight,
                    CaptureDraftState.FormatScale(CaptureScalePolicy.MaxScale)));
            }
        }
        else
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(BazookaLensTheme.MutedText, maxLabel);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.Tf(
                    "size.max_scale_tooltip",
                    ResizeProbeService.MaxDeviceRouteDimension,
                    viewportWidth,
                    viewportHeight,
                    CaptureDraftState.FormatScale(CaptureScalePolicy.MaxScale)));
            }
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
        float presetRowWidth,
        float cardInnerRight,
        float uiScale,
        ref bool textInputActive,
        CaptureOutputSummary? summary)
    {
        draftState.SyncTargetLongEdgeIfClean(configuration);

        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        var count = TargetResolutionSolver.Presets.Length;
        var presetWidth = MathF.Max(
            BazookaLensTheme.Scaled(48f, uiScale),
            (presetRowWidth - (spacingX * (count - 1))) / count);

        for (var i = 0; i < count; i++)
        {
            if (i > 0)
                ImGui.SameLine();

            var (label, edge) = TargetResolutionSolver.Presets[i];
            var isActive = configuration.TargetLongEdge == edge;
            if (DrawModeButton($"{label}px##TargetEdge_{edge}", isActive, presetWidth))
            {
                configuration.TargetLongEdge = edge;
                configuration.Save();
                draftState.SyncTargetLongEdgeFromConfiguration(edge);
            }
        }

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

        var rowScreenY = ImGui.GetItemRectMin().Y;
        var rowHeight = ImGui.GetItemRectSize().Y;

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

        ImGui.SameLine(0f, BazookaLensTheme.Scaled(4f, uiScale));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            string.Create(CultureInfo.InvariantCulture, $"px \u2192 {CaptureDraftState.FormatScale(effectiveScale)}x"));
        if (ImGui.IsItemHovered())
        {
            var sourceLabel = configuration.RegionEnabled ? Loc.T("size.source.region") : Loc.T("size.source.viewport");
            ImGui.SetTooltip(Loc.Tf(
                "size.target_range_tooltip",
                TargetResolutionSolver.MinTargetLongEdge,
                TargetResolutionSolver.MaxTargetLongEdge,
                sourceLabel,
                solved.SourceLongEdge));
        }

        var maxLabel = Loc.Tf("size.max_scale", CaptureDraftState.FormatScale(maxSafeScale));
        var maxLabelSize = ImGui.CalcTextSize(maxLabel);
        var maxScreenX = cardInnerRight - maxLabelSize.X;
        if (maxScreenX > ImGui.GetItemRectMax().X + spacingX)
        {
            var textY = rowScreenY + ((rowHeight - maxLabelSize.Y) * 0.5f);
            ImGui.SetCursorScreenPos(new Vector2(maxScreenX, textY));
            ImGui.TextColored(BazookaLensTheme.MutedText, maxLabel);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetItemRectMin().X, rowScreenY));
            ImGui.Dummy(new Vector2(maxLabelSize.X, rowHeight));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.Tf("size.target_max_tooltip", ResizeProbeService.MaxDeviceRouteDimension, viewportWidth, viewportHeight));
        }
        else
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(BazookaLensTheme.MutedText, maxLabel);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.Tf("size.target_max_tooltip", ResizeProbeService.MaxDeviceRouteDimension, viewportWidth, viewportHeight));
        }

        var capNotice = summary?.TargetCapNotice ?? solved.CapNotice;
        if (capNotice is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.WarningText);
            ImGui.TextWrapped(capNotice);
            ImGui.PopStyleColor();
        }
    }

    private static bool DrawModeButton(string label, bool isActive, float width)
    {
        if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
        }

        var clicked = ImGui.Button(label, new Vector2(width, 0f));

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
        float width,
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

        var clicked = ImGui.Button($"{label}##ScalePreset_{label}", new Vector2(width, 0f));

        if (isActive)
            ImGui.PopStyleColor(3);

        if (isDisabled)
            ImGui.EndDisabled();

        if (isDisabled && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(Loc.Tf(
                "size.preset_disabled_tooltip",
                ResizeProbeService.MaxDeviceRouteDimension,
                viewportWidth,
                viewportHeight,
                CaptureDraftState.FormatScale(maxSafeScale)));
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
        ImGui.TextColored(BazookaLensTheme.SectionTitleText, title);
    }
}
