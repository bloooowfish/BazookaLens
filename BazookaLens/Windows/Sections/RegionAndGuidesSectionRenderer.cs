using System;
using System.Collections.Generic;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BazookaLens.Windows.Sections;

internal static class RegionAndGuidesSectionRenderer
{
    private const float LogicalNumberInputWidth = 64f;
    private const float LogicalComboWidth = 156f;

    public static readonly string[] GuideModeLabels =
    [
        "None",
        "Rule of Thirds",
        "Center Cross",
        "Grid",
        "Golden Ratio",
        "Diagonals",
        "Golden Spiral",
        "Circle Safe Area",
    ];

    public static readonly ReShadeWaitPolicy[] WaitPolicies =
    [
        ReShadeWaitPolicy.Fast,
        ReShadeWaitPolicy.Auto,
        ReShadeWaitPolicy.Long,
    ];

    public static readonly string[] WaitPolicyLabels =
    [
        "Fast",
        "Auto",
        "Long",
    ];

    public static readonly (string Label, double? Ratio)[] AspectDropdownEntries = BuildAspectDropdownEntries();

    public static string[] GetLocalizedGuideModeLabels() =>
    [
        Loc.T("guide.none"),
        Loc.T("guide.rule_of_thirds"),
        Loc.T("guide.center_cross"),
        Loc.T("guide.grid"),
        Loc.T("guide.golden_ratio"),
        Loc.T("guide.diagonals"),
        Loc.T("guide.golden_spiral"),
        Loc.T("guide.circle_safe"),
    ];

    public static string[] GetLocalizedWaitPolicyLabels() =>
    [
        Loc.T("wait.fast"),
        Loc.T("wait.auto"),
        Loc.T("wait.long"),
    ];

    public static string[] GetLocalizedTimerLabels() =>
    [
        Loc.T("common.off"),
        Loc.Tf("common.seconds_short", 3),
        Loc.Tf("common.seconds_short", 5),
        Loc.Tf("common.seconds_short", 10),
    ];

    public static void DrawFrameAndGuides(
        Configuration configuration,
        CaptureDraftState draftState,
        RegionOverlayWindow regionOverlayWindow,
        FramingPreviewOverlayWindow? framingPreviewOverlayWindow,
        CaptureOutputSummary summary,
        int viewportWidth,
        int viewportHeight,
        float uiScale,
        ref bool showExactRegionInputs,
        ref bool textInputActive)
    {
        var frameCard = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 7f));

        DrawFrameSection(
            configuration,
            draftState,
            regionOverlayWindow,
            framingPreviewOverlayWindow,
            summary,
            viewportWidth,
            viewportHeight,
            frameCard.InnerWidth,
            frameCard.InnerRight,
            uiScale,
            ref showExactRegionInputs,
            ref textInputActive);

        BazookaLensTheme.EndSurfaceCard(in frameCard);

        ImGui.Spacing();

        var guideCard = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(8f, 6f));
        DrawGuideWaitTimerCardContents(configuration, draftState, guideCard.InnerWidth, uiScale, ref textInputActive);
        BazookaLensTheme.EndSurfaceCard(in guideCard);
    }

    public static void DrawWaitPolicySection(Configuration configuration, float uiScale)
    {
        ScaleSectionRenderer.DrawSectionHeader(Loc.T("main.wait"));
        var waitIndex = Array.IndexOf(WaitPolicies, configuration.WaitPolicy);
        if (waitIndex < 0)
            waitIndex = 1;

        var waitLabels = GetLocalizedWaitPolicyLabels();
        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(LogicalComboWidth, uiScale));
        if (ImGui.Combo("##MainWaitPolicy", ref waitIndex, waitLabels, waitLabels.Length))
        {
            configuration.WaitPolicy = WaitPolicies[waitIndex];
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.wait_tooltip"));
    }

    public static string GetCurrentAspectLabel(Configuration configuration)
    {
        if (!configuration.RegionEnabled || configuration.Region is not { } region)
            return Loc.T("main.mode.full");

        if (!configuration.AspectLock)
            return Loc.Tf("frame.aspect_free_with_ratio", RegionAspectPreset.FormatAspectRatio(region.Width, region.Height));

        return RegionAspectPreset.FormatAspectRatio(region.Width, region.Height);
    }

    public static bool DrawAspectCombo(
        string comboId,
        Configuration configuration,
        CaptureDraftState? draftState,
        int viewportWidth,
        int viewportHeight,
        float width,
        bool compactPreviewLabel)
    {
        var changed = false;
        var preview = compactPreviewLabel
            ? (configuration.Region is { } r ? RegionAspectPreset.FormatAspectRatio(r.Width, r.Height) : Loc.T("frame.aspect_free"))
            : GetCurrentAspectLabel(configuration);

        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo(comboId, preview))
        {
            var currentRegion = configuration.Region;
            var currentRatio = currentRegion is { Width: > 0, Height: > 0 }
                ? currentRegion.Value.Width / (double)currentRegion.Value.Height
                : (double?)null;

            for (var i = 0; i < AspectDropdownEntries.Length; i++)
            {
                var (label, ratio) = AspectDropdownEntries[i];
                var isSelected = ratio is null
                    ? !configuration.AspectLock
                    : configuration.AspectLock && currentRatio.HasValue && Math.Abs(currentRatio.Value - ratio.Value) <= 0.015;

                var displayLabel = ratio is null ? Loc.T("frame.aspect_free") : label;
                if (ImGui.Selectable($"{displayLabel}##AspectOpt_{i}", isSelected))
                {
                    if (ratio is null)
                    {
                        configuration.AspectLock = false;
                        configuration.Save();
                    }
                    else
                    {
                        var nextRegion = RegionAspectPreset.ApplyPreset(configuration.Region, ratio, viewportWidth, viewportHeight);
                        configuration.Region = nextRegion;
                        configuration.RegionEnabled = true;
                        configuration.AspectLock = true;
                        configuration.Save();
                        draftState?.SyncRegion(nextRegion);
                    }

                    changed = true;
                }

                if (isSelected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    public static bool DrawGuideModeCombo(string comboId, Configuration configuration, float width)
    {
        var guideIndex = Math.Clamp((int)configuration.GuideMode, 0, GuideModeLabels.Length - 1);
        var labels = GetLocalizedGuideModeLabels();
        ImGui.SetNextItemWidth(width);
        if (ImGui.Combo(comboId, ref guideIndex, labels, labels.Length))
        {
            configuration.GuideMode = (GuideMode)guideIndex;
            configuration.Save();
            return true;
        }

        return false;
    }

    private static void DrawFrameSection(
        Configuration configuration,
        CaptureDraftState draftState,
        RegionOverlayWindow regionOverlayWindow,
        FramingPreviewOverlayWindow? framingPreviewOverlayWindow,
        CaptureOutputSummary summary,
        int viewportWidth,
        int viewportHeight,
        float cardInnerWidth,
        float cardInnerRight,
        float uiScale,
        ref bool showExactRegionInputs,
        ref bool textInputActive)
    {
        var style = ImGui.GetStyle();
        var btnHeight = ImGui.GetFrameHeight();
        var iconBtnSize = new Vector2(btnHeight, btnHeight);
        var rowStartScreenX = ImGui.GetCursorScreenPos().X;

        // Row 1: Full / Region | Edit / Preview | Aspect dropdown
        if (DrawAccentToggleButton($"{Loc.T("main.mode.full")}##FrameModeFull", !configuration.RegionEnabled))
            DisableRegion(configuration, draftState, regionOverlayWindow);

        ImGui.SameLine();
        if (DrawAccentToggleButton($"{Loc.T("main.mode.region")}##FrameModeRegion", configuration.RegionEnabled))
            EnableRegionFromToggle(configuration, draftState, viewportWidth, viewportHeight);

        ImGui.SameLine();
        BazookaLensTheme.DrawVerticalDivider(uiScale);

        ImGui.SameLine();
        var isOverlayOpen = regionOverlayWindow.IsOpen;
        if (BazookaLensTheme.DrawIconButton("EditOverlay", FontAwesomeIcon.Crop, iconBtnSize, isOverlayOpen))
        {
            if (isOverlayOpen)
            {
                regionOverlayWindow.CloseEditor();
            }
            else
            {
                EnableRegionForEditing(configuration, draftState, viewportWidth, viewportHeight);
                regionOverlayWindow.OpenEditor();
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(isOverlayOpen ? Loc.T("frame.edit_close_tooltip") : Loc.T("frame.edit_open_tooltip"));

        ImGui.SameLine();
        var isPreviewOpen = framingPreviewOverlayWindow?.IsOpen == true;
        if (BazookaLensTheme.DrawIconButton("FramingPreview", FontAwesomeIcon.Eye, iconBtnSize, isPreviewOpen))
        {
            if (framingPreviewOverlayWindow is not null)
                framingPreviewOverlayWindow.IsOpen = !framingPreviewOverlayWindow.IsOpen;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.preview_tooltip"));

        ImGui.SameLine();
        var usedWidth = ImGui.GetCursorScreenPos().X - rowStartScreenX;
        var aspectWidth = MathF.Max(BazookaLensTheme.Scaled(64f, uiScale), cardInnerWidth - usedWidth);
        DrawAspectCombo(
            "##RegionAspectDropdown",
            configuration,
            draftState,
            viewportWidth,
            viewportHeight,
            aspectWidth,
            compactPreviewLabel: true);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.aspect_tooltip"));

        if (summary.IsRegionOutOfBounds && configuration.Region is { } outOfBoundsRegion)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.WarningText);
            ImGui.TextWrapped(Loc.T("frame.out_of_bounds"));
            ImGui.PopStyleColor();

            if (ImGui.Button($"{Loc.T("frame.clamp")}##RegionClamp"))
            {
                var clamped = RegionSelectionDefaults.ClampRegion(outOfBoundsRegion, viewportWidth, viewportHeight);
                configuration.Region = clamped;
                configuration.Save();
                draftState.SyncRegion(clamped);
            }
        }

        // Row 2: Flip, Lock, Center, 75%, and screen-aligned X/Y toggle inside card padding.
        ImGui.BeginDisabled(!configuration.RegionEnabled);

        if (BazookaLensTheme.DrawIconButton("FlipRegionAspect", FontAwesomeIcon.ExchangeAlt, iconBtnSize))
        {
            var current = configuration.Region ?? RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
            var flippedRatio = current.Width > 0 ? current.Height / (double)current.Width : 1.0;
            var nextRegion = RegionAspectPreset.ApplyPreset(current, flippedRatio, viewportWidth, viewportHeight);
            configuration.Region = nextRegion;
            configuration.RegionEnabled = true;
            configuration.Save();
            draftState.SyncRegion(nextRegion);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.flip_tooltip"));

        ImGui.SameLine();
        if (BazookaLensTheme.DrawIconButton(
            "LockRegionAspect",
            configuration.AspectLock ? FontAwesomeIcon.Lock : FontAwesomeIcon.Unlock,
            iconBtnSize,
            configuration.AspectLock))
        {
            configuration.AspectLock = !configuration.AspectLock;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(configuration.AspectLock ? Loc.T("frame.lock_on_tooltip") : Loc.T("frame.lock_off_tooltip"));

        ImGui.SameLine();
        if (BazookaLensTheme.DrawIconButton("CenterRegion", FontAwesomeIcon.Crosshairs, iconBtnSize))
        {
            var current = configuration.Region ?? RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
            var centered = new RegionSelectionState(current.X, current.Y, current.Width, current.Height)
                .CenterInViewport(viewportWidth, viewportHeight);
            var nextRegion = new CaptureRegion(centered.X, centered.Y, centered.Width, centered.Height);
            configuration.Region = nextRegion;
            configuration.RegionEnabled = true;
            configuration.Save();
            draftState.SyncRegion(nextRegion);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.center_tooltip"));

        ImGui.SameLine();
        if (ImGui.Button("75%##Region"))
        {
            var nextRegion = RegionSelectionDefaults.CreateCenteredRegion(viewportWidth, viewportHeight);
            configuration.Region = nextRegion;
            configuration.RegionEnabled = true;
            configuration.Save();
            draftState.SyncRegion(nextRegion);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.reset_75_tooltip"));

        var rowScreenY = ImGui.GetItemRectMin().Y;
        var prevRightScreenX = ImGui.GetItemRectMax().X;
        const string exactVisibleText = "X/Y";
        var exactButtonWidth = ImGui.CalcTextSize(exactVisibleText).X + (style.FramePadding.X * 2f);
        var exactScreenX = cardInnerRight - exactButtonWidth;
        if (exactScreenX > prevRightScreenX + style.ItemSpacing.X)
            ImGui.SetCursorScreenPos(new Vector2(exactScreenX, rowScreenY));
        else
            ImGui.SameLine();

        if (DrawAccentToggleButton("X/Y##ExactPositionToggle", showExactRegionInputs))
            showExactRegionInputs = !showExactRegionInputs;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.exact_tooltip"));

        if (showExactRegionInputs)
            DrawRegionNumericInputs(configuration, draftState, viewportWidth, viewportHeight, cardInnerWidth, uiScale, ref textInputActive);

        ImGui.EndDisabled();
    }

    private static void DrawRegionNumericInputs(
        Configuration configuration,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight,
        float cardInnerWidth,
        float uiScale,
        ref bool textInputActive)
    {
        var displayRegion = configuration.Region ?? CaptureRegion.Full(viewportWidth, viewportHeight);
        draftState.SyncRegionIfClean(displayRegion, configuration.RegionEnabled);

        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        var labelPad = BazookaLensTheme.Scaled(14f, uiScale);
        var colWidth = MathF.Max(BazookaLensTheme.Scaled(42f, uiScale), (cardInnerWidth - (spacingX * 3f)) / 4f);
        var inputWidth = MathF.Max(BazookaLensTheme.Scaled(30f, uiScale), colWidth - labelPad);

        var x = draftState.RegionDraftX;
        var y = draftState.RegionDraftY;
        var w = draftState.RegionDraftW;
        var h = draftState.RegionDraftH;

        var edited = false;
        var commit = false;

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, "X");
        ImGui.SameLine(0f, BazookaLensTheme.Scaled(3f, uiScale));
        ImGui.SetNextItemWidth(inputWidth);
        var xSubmitted = ImGui.InputInt("##RegionX", ref x, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= xSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, "Y");
        ImGui.SameLine(0f, BazookaLensTheme.Scaled(3f, uiScale));
        ImGui.SetNextItemWidth(inputWidth);
        var ySubmitted = ImGui.InputInt("##RegionY", ref y, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= ySubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, "W");
        ImGui.SameLine(0f, BazookaLensTheme.Scaled(3f, uiScale));
        ImGui.SetNextItemWidth(inputWidth);
        var wSubmitted = ImGui.InputInt("##RegionW", ref w, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= wSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(BazookaLensTheme.MutedText, "H");
        ImGui.SameLine(0f, BazookaLensTheme.Scaled(3f, uiScale));
        ImGui.SetNextItemWidth(MathF.Max(BazookaLensTheme.Scaled(30f, uiScale), inputWidth - BazookaLensTheme.Scaled(2f, uiScale)));
        var hSubmitted = ImGui.InputInt("##RegionH", ref h, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
        edited |= ImGui.IsItemEdited();
        commit |= hSubmitted || ImGui.IsItemDeactivatedAfterEdit();
        textInputActive |= ImGui.IsItemActive();

        draftState.RegionDraftX = x;
        draftState.RegionDraftY = y;
        draftState.RegionDraftW = w;
        draftState.RegionDraftH = h;

        if (edited)
            draftState.MarkRegionEdited();

        if (commit)
            draftState.CommitRegionDraft(configuration, viewportWidth, viewportHeight);
    }

    private static void DrawGuideWaitTimerCardContents(
        Configuration configuration,
        CaptureDraftState draftState,
        float cardInnerWidth,
        float uiScale,
        ref bool textInputActive)
    {
        var style = ImGui.GetStyle();
        var spacingX = style.ItemSpacing.X;
        var usableWidth = MathF.Max(120f, cardInnerWidth - (spacingX * 2f));
        var guideWidth = MathF.Floor(usableWidth * 0.48f);
        var waitWidth = MathF.Floor(usableWidth * 0.26f);
        var timerWidth = MathF.Max(BazookaLensTheme.Scaled(52f, uiScale), usableWidth - guideWidth - waitWidth);

        var startPos = ImGui.GetCursorScreenPos();
        var col0X = startPos.X;
        var col1X = col0X + guideWidth + spacingX;
        var col2X = col1X + waitWidth + spacingX;
        var labelY = startPos.Y;
        var comboY = labelY + ImGui.GetTextLineHeight() + BazookaLensTheme.Scaled(3f, uiScale);

        // Row 1: Labels on an identical Y baseline (avoids ImGui BeginGroup+SameLine FramePadding offset).
        ImGui.SetCursorScreenPos(new Vector2(col0X, labelY));
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("main.guide"));
        ImGui.SetCursorScreenPos(new Vector2(col1X, labelY));
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("main.wait"));
        ImGui.SetCursorScreenPos(new Vector2(col2X, labelY));
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("main.timer"));

        // Row 2: All three dropdowns on an identical Y coordinate aligned to their column X.
        ImGui.SetCursorScreenPos(new Vector2(col0X, comboY));
        DrawGuideModeCombo("##MainGuideMode", configuration, guideWidth);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.guide_tooltip"));

        ImGui.SetCursorScreenPos(new Vector2(col1X, comboY));
        var waitIndex = Array.IndexOf(WaitPolicies, configuration.WaitPolicy);
        if (waitIndex < 0)
            waitIndex = 1;
        var waitLabels = GetLocalizedWaitPolicyLabels();
        ImGui.SetNextItemWidth(waitWidth);
        if (ImGui.Combo("##MainWaitPolicy", ref waitIndex, waitLabels, waitLabels.Length))
        {
            configuration.WaitPolicy = WaitPolicies[waitIndex];
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.wait_tooltip"));

        ImGui.SetCursorScreenPos(new Vector2(col2X, comboY));
        var snappedTimer = CountdownController.SnapSeconds(configuration.CountdownSeconds);
        var timerIndex = Array.IndexOf(CountdownController.Presets, snappedTimer);
        if (timerIndex < 0)
            timerIndex = 0;
        var timerLabels = GetLocalizedTimerLabels();
        ImGui.SetNextItemWidth(timerWidth);
        if (ImGui.Combo("##MainCountdownTimer", ref timerIndex, timerLabels, timerLabels.Length))
        {
            configuration.CountdownSeconds = CountdownController.Presets[timerIndex];
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Loc.T("frame.timer_tooltip"));

        if (configuration.GuideMode == GuideMode.GoldenSpiral)
        {
            var orientationDisplay = Math.Clamp(configuration.GoldenSpiralOrientation, 0, 3) + 1;
            if (ImGui.Button($"{Loc.Tf("frame.spiral_flip", orientationDisplay)}##GoldenSpiralFlip"))
            {
                configuration.GoldenSpiralOrientation = (configuration.GoldenSpiralOrientation + 1) % 4;
                configuration.Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.T("frame.spiral_flip_tooltip"));
        }
        else if (configuration.GuideMode == GuideMode.Grid)
        {
            draftState.SyncGridIfClean(configuration);

            var inputWidth = BazookaLensTheme.Scaled(LogicalNumberInputWidth, uiScale);
            var rows = draftState.GridRowsDraft;
            var cols = draftState.GridColumnsDraft;

            ImGui.SetNextItemWidth(inputWidth);
            var rowsSubmitted = ImGui.InputInt($"{Loc.T("frame.grid_rows")}##GridRows", ref rows, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
            var edited = ImGui.IsItemEdited();
            var commit = rowsSubmitted || ImGui.IsItemDeactivatedAfterEdit();
            textInputActive |= ImGui.IsItemActive();

            ImGui.SameLine();
            ImGui.SetNextItemWidth(inputWidth);
            var colsSubmitted = ImGui.InputInt($"{Loc.T("frame.grid_cols")}##GridColumns", ref cols, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
            edited |= ImGui.IsItemEdited();
            commit |= colsSubmitted || ImGui.IsItemDeactivatedAfterEdit();
            textInputActive |= ImGui.IsItemActive();

            draftState.GridRowsDraft = rows;
            draftState.GridColumnsDraft = cols;

            if (edited)
                draftState.MarkGridEdited();

            if (commit)
                draftState.CommitGridDraft(configuration);
        }
    }

    private static bool DrawAccentToggleButton(string label, bool isActive)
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

    private static void EnableRegionFromToggle(
        Configuration configuration,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight)
    {
        var nextRegion = CaptureDraftState.ResolveRegionForActivation(
            configuration.Region,
            regionCurrentlyEnabled: false,
            viewportWidth,
            viewportHeight);
        configuration.Region = nextRegion;
        configuration.RegionEnabled = true;
        configuration.Save();
        draftState.SyncRegion(nextRegion);
    }

    private static void DisableRegion(
        Configuration configuration,
        CaptureDraftState draftState,
        RegionOverlayWindow regionOverlayWindow)
    {
        configuration.RegionEnabled = false;
        configuration.Save();
        draftState.ClearRegionSync();
        regionOverlayWindow.CloseEditor();
    }

    internal static void EnableRegionForEditing(
        Configuration configuration,
        CaptureDraftState draftState,
        int viewportWidth,
        int viewportHeight)
    {
        var nextRegion = CaptureDraftState.ResolveRegionForActivation(
            configuration.Region,
            configuration.RegionEnabled,
            viewportWidth,
            viewportHeight);
        configuration.Region = nextRegion;
        configuration.RegionEnabled = true;
        configuration.Save();
        draftState.SyncRegion(nextRegion);
    }

    private static (string Label, double? Ratio)[] BuildAspectDropdownEntries()
    {
        var entries = new List<(string Label, double? Ratio)>(16)
        {
            ("Free", null),
        };

        foreach (var preset in RegionAspectPreset.RatioPresets)
        {
            entries.Add((preset.Label, preset.Ratio));
            if (preset.CanFlip && preset.FlippedLabel is not null && preset.FlippedRatio is not null)
                entries.Add((preset.FlippedLabel, preset.FlippedRatio));
        }

        return entries.ToArray();
    }
}
