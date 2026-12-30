using System;
using System.Collections.Generic;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.Diagnostics;
using BazookaLens.UI;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;

namespace BazookaLens.Windows.Sections;

internal static class RegionAndGuidesSectionRenderer
{
    private const float LogicalNumberInputWidth = 64f;
    private const float LogicalComboWidth = 156f;

    private static readonly string[] TimerLabels = ["Off", "3s", "5s", "10s"];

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
        var card = BazookaLensTheme.BeginSurfaceCard(uiScale, new Vector2(6f, 5f));

        DrawFrameSection(
            configuration,
            draftState,
            regionOverlayWindow,
            framingPreviewOverlayWindow,
            summary,
            viewportWidth,
            viewportHeight,
            card.InnerWidth,
            uiScale,
            ref showExactRegionInputs,
            ref textInputActive);

        BazookaLensTheme.EndSurfaceCard(in card);

        ImGui.Spacing();

        DrawGuideWaitTimerRow(configuration, draftState, uiScale, ref textInputActive);
    }

    public static void DrawWaitPolicySection(Configuration configuration, float uiScale)
    {
        ScaleSectionRenderer.DrawSectionHeader("WAIT");
        var waitIndex = Array.IndexOf(WaitPolicies, configuration.WaitPolicy);
        if (waitIndex < 0)
            waitIndex = 1;

        ImGui.SetNextItemWidth(BazookaLensTheme.Scaled(LogicalComboWidth, uiScale));
        if (ImGui.Combo("Wait Policy##MainWaitPolicy", ref waitIndex, WaitPolicyLabels, WaitPolicyLabels.Length))
        {
            configuration.WaitPolicy = WaitPolicies[waitIndex];
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "Fast: minimal frames for stateless/quick captures. Auto (default): balanced per-shader wait. Long: extra settle frames for heavy temporal or DOF presets.");
        }
    }

    public static string GetCurrentAspectLabel(Configuration configuration)
    {
        if (!configuration.RegionEnabled || configuration.Region is not { } region)
            return "Full";

        if (!configuration.AspectLock)
            return $"Free ({RegionAspectPreset.FormatAspectRatio(region.Width, region.Height)})";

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
            ? (configuration.Region is { } r ? RegionAspectPreset.FormatAspectRatio(r.Width, r.Height) : "Free")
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

                if (ImGui.Selectable($"{label}##AspectOpt_{i}", isSelected))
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
        ImGui.SetNextItemWidth(width);
        if (ImGui.Combo(comboId, ref guideIndex, GuideModeLabels, GuideModeLabels.Length))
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
        float uiScale,
        ref bool showExactRegionInputs,
        ref bool textInputActive)
    {
        var style = ImGui.GetStyle();
        var btnHeight = ImGui.GetFrameHeight();
        var iconBtnSize = new Vector2(btnHeight, btnHeight);
        var rowStartX = ImGui.GetCursorPosX();

        // Row 1: Full / Region | Edit / Preview | Aspect dropdown
        if (DrawAccentToggleButton("Full##FrameModeFull", !configuration.RegionEnabled))
            DisableRegion(configuration, draftState, regionOverlayWindow);

        ImGui.SameLine();
        if (DrawAccentToggleButton("Region##FrameModeRegion", configuration.RegionEnabled))
            EnableRegionFromToggle(configuration, draftState, viewportWidth, viewportHeight);

        ImGui.SameLine();
        BazookaLensTheme.DrawVerticalDivider(uiScale);

        ImGui.SameLine();
        var isOverlayOpen = regionOverlayWindow.IsOpen;
        if (DrawAccentIconButton("EditOverlay", FontAwesomeIcon.Crop, iconBtnSize, isOverlayOpen))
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
            ImGui.SetTooltip(isOverlayOpen ? "Close interactive crop overlay." : "Open interactive crop overlay on the game viewport.");

        ImGui.SameLine();
        var isPreviewOpen = framingPreviewOverlayWindow?.IsOpen == true;
        if (DrawAccentIconButton("FramingPreview", FontAwesomeIcon.Eye, iconBtnSize, isPreviewOpen))
        {
            if (framingPreviewOverlayWindow is not null)
                framingPreviewOverlayWindow.IsOpen = !framingPreviewOverlayWindow.IsOpen;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Toggle click-through framing preview overlay while posing in GPose.");

        ImGui.SameLine();
        var usedWidth = ImGui.GetCursorPosX() - rowStartX;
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
            ImGui.SetTooltip("Choose crop aspect ratio preset.");

        if (summary.IsRegionOutOfBounds && configuration.Region is { } outOfBoundsRegion)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, BazookaLensTheme.WarningText);
            ImGui.TextWrapped("Region exceeds current viewport and will be clamped.");
            ImGui.PopStyleColor();

            if (ImGui.Button("Clamp##RegionClamp"))
            {
                var clamped = RegionSelectionDefaults.ClampRegion(outOfBoundsRegion, viewportWidth, viewportHeight);
                configuration.Region = clamped;
                configuration.Save();
                draftState.SyncRegion(clamped);
            }
        }

        // Row 2: Flip, Lock, Center, 75%, and right-aligned X/Y toggle.
        ImGui.BeginDisabled(!configuration.RegionEnabled);

        if (ImGuiComponents.IconButton("FlipRegionAspect", FontAwesomeIcon.ExchangeAlt, iconBtnSize))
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
            ImGui.SetTooltip("Flip width and height aspect ratio.");

        ImGui.SameLine();
        if (DrawAccentIconButton(
            "LockRegionAspect",
            configuration.AspectLock ? FontAwesomeIcon.Lock : FontAwesomeIcon.Unlock,
            iconBtnSize,
            configuration.AspectLock))
        {
            configuration.AspectLock = !configuration.AspectLock;
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(configuration.AspectLock ? "Aspect lock ON (click to unlock)." : "Aspect lock OFF (click to lock).");

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("CenterRegion", FontAwesomeIcon.Crosshairs, iconBtnSize))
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
            ImGui.SetTooltip("Center crop frame in viewport.");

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
            ImGui.SetTooltip("Reset to 75% centered frame.");

        const string exactVisibleText = "X/Y";
        var exactButtonWidth = ImGui.CalcTextSize(exactVisibleText).X + (style.FramePadding.X * 2f);
        var exactRightX = rowStartX + cardInnerWidth - exactButtonWidth;
        if (exactRightX > ImGui.GetCursorPosX() + style.ItemSpacing.X)
            ImGui.SameLine(exactRightX);
        else
            ImGui.SameLine();

        if (DrawAccentToggleButton("X/Y##ExactPositionToggle", showExactRegionInputs))
            showExactRegionInputs = !showExactRegionInputs;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Toggle exact X / Y / W / H pixel inputs.");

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

    private static void DrawGuideWaitTimerRow(
        Configuration configuration,
        CaptureDraftState draftState,
        float uiScale,
        ref bool textInputActive)
    {
        var spacingX = ImGui.GetStyle().ItemSpacing.X;
        var availWidth = MathF.Max(180f, ImGui.GetContentRegionAvail().X);
        var usableWidth = MathF.Max(120f, availWidth - (spacingX * 2f));
        var guideWidth = MathF.Floor(usableWidth * 0.50f);
        var waitWidth = MathF.Floor(usableWidth * 0.26f);
        var timerWidth = MathF.Max(BazookaLensTheme.Scaled(52f, uiScale), usableWidth - guideWidth - waitWidth);

        DrawGuideModeCombo("##MainGuideMode", configuration, guideWidth);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Composition guide shown in Region Overlay and Framing Preview. Never captured.");

        ImGui.SameLine();
        var waitIndex = Array.IndexOf(WaitPolicies, configuration.WaitPolicy);
        if (waitIndex < 0)
            waitIndex = 1;
        ImGui.SetNextItemWidth(waitWidth);
        if (ImGui.Combo("##MainWaitPolicy", ref waitIndex, WaitPolicyLabels, WaitPolicyLabels.Length))
        {
            configuration.WaitPolicy = WaitPolicies[waitIndex];
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "Wait policy\nFast: minimal frames for quick captures.\nAuto (default): balanced per-shader wait.\nLong: extra settle frames for heavy temporal or DOF presets.");
        }

        ImGui.SameLine();
        var snappedTimer = CountdownController.SnapSeconds(configuration.CountdownSeconds);
        var timerIndex = Array.IndexOf(CountdownController.Presets, snappedTimer);
        if (timerIndex < 0)
            timerIndex = 0;
        ImGui.SetNextItemWidth(timerWidth);
        if (ImGui.Combo("##MainCountdownTimer", ref timerIndex, TimerLabels, TimerLabels.Length))
        {
            configuration.CountdownSeconds = CountdownController.Presets[timerIndex];
            configuration.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Self-timer delay (Off / 3s / 5s / 10s) before capture starts.");

        if (configuration.GuideMode == GuideMode.GoldenSpiral)
        {
            var orientationDisplay = Math.Clamp(configuration.GoldenSpiralOrientation, 0, 3) + 1;
            if (ImGui.Button($"Flip Spiral ({orientationDisplay}/4)##GoldenSpiralFlip"))
            {
                configuration.GoldenSpiralOrientation = (configuration.GoldenSpiralOrientation + 1) % 4;
                configuration.Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Cycle Golden Spiral corner orientation (4 orientations).");
        }
        else if (configuration.GuideMode == GuideMode.Grid)
        {
            draftState.SyncGridIfClean(configuration);

            var inputWidth = BazookaLensTheme.Scaled(LogicalNumberInputWidth, uiScale);
            var rows = draftState.GridRowsDraft;
            var cols = draftState.GridColumnsDraft;

            ImGui.SetNextItemWidth(inputWidth);
            var rowsSubmitted = ImGui.InputInt("Rows##GridRows", ref rows, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
            var edited = ImGui.IsItemEdited();
            var commit = rowsSubmitted || ImGui.IsItemDeactivatedAfterEdit();
            textInputActive |= ImGui.IsItemActive();

            ImGui.SameLine();
            ImGui.SetNextItemWidth(inputWidth);
            var colsSubmitted = ImGui.InputInt("Cols##GridColumns", ref cols, 0, 0, "%d", ImGuiInputTextFlags.EnterReturnsTrue);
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

    private static bool DrawAccentIconButton(string id, FontAwesomeIcon icon, Vector2 size, bool isActive)
    {
        if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.AccentActive);
        }

        var clicked = ImGuiComponents.IconButton(id, icon, size);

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
