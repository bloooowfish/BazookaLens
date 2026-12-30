using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace BazookaLens.Windows.Sections;

internal static class LastCaptureFooterRenderer
{
    private static readonly Vector2 LogicalThumbnailSize = new(76f, 43f);

    public static void Draw(
        Configuration configuration,
        CaptureUiState captureUiState,
        CaptureOutputActions outputActions,
        Func<int>? pendingSaveCountProvider,
        Func<string?>? currentSavingFileProvider,
        float footerHeight,
        float uiScale,
        Func<int>? historyCountProvider = null,
        Action? toggleHistoryWindow = null,
        Func<Guid?, (ImTextureID Handle, Vector2 Size)?>? thumbnailProvider = null,
        Action<Guid>? openLoupeForEntry = null)
    {
        var childFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        var padding = BazookaLensTheme.Scaled(new Vector2(8f, 7f), uiScale);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, BazookaLensTheme.SurfaceCardAltFill);
        ImGui.PushStyleColor(ImGuiCol.Border, BazookaLensTheme.SurfaceCardBorder);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, BazookaLensTheme.Scaled(BazookaLensTheme.CardRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, padding);

        var opened = ImGui.BeginChild("##LastCaptureFooter", new Vector2(0f, footerHeight), true, childFlags);
        if (!opened)
        {
            ImGui.EndChild();
            ImGui.PopStyleVar(2);
            ImGui.PopStyleColor(2);
            return;
        }

        var thumbSize = BazookaLensTheme.Scaled(LogicalThumbnailSize, uiScale);
        var contentStart = ImGui.GetCursorScreenPos();
        var availSize = ImGui.GetContentRegionAvail();
        var verticalOffset = MathF.Max(0f, (availSize.Y - thumbSize.Y) * 0.5f);
        var thumbMin = new Vector2(contentStart.X, contentStart.Y + verticalOffset);
        var thumbMax = thumbMin + thumbSize;

        var pendingCount = pendingSaveCountProvider?.Invoke() ?? 0;
        var currentSavingFile = currentSavingFileProvider?.Invoke();
        var transientFeedback = outputActions.GetActiveFeedback();
        var lastResult = captureUiState.LastResult;

        var liveThumbnail = pendingCount == 0 && captureUiState.LastError is null && lastResult is not null
            ? thumbnailProvider?.Invoke(null)
            : null;

        DrawThumbnailSlot(
            thumbMin,
            thumbMax,
            thumbSize,
            lastResult,
            pendingCount,
            captureUiState.LastError,
            liveThumbnail,
            openLoupeForEntry,
            uiScale);

        var gap = BazookaLensTheme.Scaled(8f, uiScale);
        var rightX = thumbMax.X + gap;
        var rightEdge = contentStart.X + availSize.X;
        var rightWidth = MathF.Max(40f, rightEdge - rightX);
        var (statusText, tooltipText, statusColor) = ResolveStatusLine(
            pendingCount,
            currentSavingFile,
            transientFeedback,
            captureUiState,
            lastResult);

        // Line 1: guaranteed single-line clipped status text with full-text hover tooltip.
        var line1Height = ImGui.GetTextLineHeight();
        var line1Pos = new Vector2(rightX, thumbMin.Y);
        var line1Max = new Vector2(rightX + rightWidth, line1Pos.Y + line1Height + BazookaLensTheme.Scaled(1f, uiScale));

        var drawList = ImGui.GetWindowDrawList();
        var singleLine = SanitizeSingleLine(statusText);
        drawList.PushClipRect(line1Pos, line1Max, true);
        drawList.AddText(line1Pos, ImGui.GetColorU32(statusColor), singleLine);
        drawList.PopClipRect();

        ImGui.SetCursorScreenPos(line1Pos);
        ImGui.InvisibleButton("##LastFooterStatusHit", new Vector2(rightWidth, line1Height));
        if (ImGui.IsItemHovered() && !string.IsNullOrWhiteSpace(tooltipText))
            ImGui.SetTooltip(tooltipText);

        // Line 2: compact uniform bordered icon button bar aligned cleanly to thumbnail bottom.
        var btnHeight = ImGui.GetFrameHeight();
        var btnSize = new Vector2(btnHeight, btnHeight);
        var buttonRowY = MathF.Max(line1Pos.Y + line1Height + BazookaLensTheme.Scaled(2f, uiScale), thumbMax.Y - btnHeight);
        ImGui.SetCursorScreenPos(new Vector2(rightX, buttonRowY));

        var hasResult = lastResult is not null && !string.IsNullOrWhiteSpace(lastResult.OutputPath);
        var outputPath = lastResult?.OutputPath ?? string.Empty;

        ImGui.BeginDisabled(!hasResult);

        if (toggleHistoryWindow is null)
        {
            if (BazookaLensTheme.DrawIconButton("LastOpen", FontAwesomeIcon.ExternalLinkAlt, btnSize))
                outputActions.OpenFile(outputPath);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(Loc.T("footer.tooltip.open"));
            ImGui.SameLine();
        }

        if (BazookaLensTheme.DrawIconButton("LastCopy", FontAwesomeIcon.Copy, btnSize))
            outputActions.CopyFile(outputPath);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Loc.T("footer.tooltip.copy"));

        ImGui.SameLine();
        var shareBusy = outputActions.IsExportingShareJpg;
        var shareDisabled = !hasResult || shareBusy || !outputActions.CanExportShareJpg;
        if (shareDisabled && hasResult)
            ImGui.BeginDisabled();
        if (BazookaLensTheme.DrawIconButton("LastShareJpg", shareBusy ? FontAwesomeIcon.Spinner : FontAwesomeIcon.ShareAlt, btnSize))
            outputActions.StartShareJpgExport(outputPath);
        if (shareDisabled && hasResult)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Loc.Tf("footer.tooltip.share", configuration.ShareJpgMaxEdge));

        ImGui.SameLine();
        if (BazookaLensTheme.DrawIconButton("LastFolder", FontAwesomeIcon.FolderOpen, btnSize))
            outputActions.OpenFolderSelectingFile(outputPath);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(Loc.T("footer.tooltip.folder"));

        ImGui.EndDisabled();

        if (toggleHistoryWindow is not null)
        {
            var historyCount = Math.Max(0, historyCountProvider?.Invoke() ?? 0);
            var countText = historyCount.ToString(CultureInfo.InvariantCulture);
            var estWidth = BazookaLensTheme.MeasureIconTextButtonWidth(
                FontAwesomeIcon.History,
                countText,
                uiScale,
                padXLogical: 8f,
                gapLogical: 5f);
            var rightAlignedX = rightEdge - estWidth;
            if (rightAlignedX > ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X)
                ImGui.SetCursorScreenPos(new Vector2(rightAlignedX, buttonRowY));
            else
                ImGui.SameLine();

            if (BazookaLensTheme.DrawIconTextButton(
                "LastHistory",
                FontAwesomeIcon.History,
                countText,
                uiScale,
                size: new Vector2(estWidth, btnHeight),
                padXLogical: 8f,
                gapLogical: 5f))
            {
                toggleHistoryWindow();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Loc.Tf("footer.tooltip.history", historyCount, CaptureHistoryService.MaxEntries));
        }

        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }

    private static void DrawThumbnailSlot(
        Vector2 min,
        Vector2 max,
        Vector2 thumbSize,
        CaptureResult? lastResult,
        int pendingCount,
        string? lastError,
        (ImTextureID Handle, Vector2 Size)? liveThumbnail,
        Action<Guid>? openLoupeForEntry,
        float uiScale)
    {
        var drawList = ImGui.GetWindowDrawList();
        var rounding = BazookaLensTheme.Scaled(BazookaLensTheme.ButtonRounding, uiScale);
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(BazookaLensTheme.PanelFill), rounding);

        var canOpenLoupe = openLoupeForEntry is not null && lastResult is not null && pendingCount == 0 && lastError is null;
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton("##LastFooterThumbHit", thumbSize);
        var hovered = ImGui.IsItemHovered();

        if (liveThumbnail is { } thumb && thumb.Size.X > 0f && thumb.Size.Y > 0f)
        {
            var fitSize = RecentCapturesWindow.ComputeAspectFitSize(thumbSize, thumb.Size.X, thumb.Size.Y);
            var imgMin = min + ((thumbSize - fitSize) * 0.5f);
            var imgMax = imgMin + fitSize;
            drawList.AddImage(thumb.Handle, imgMin, imgMax);
        }
        else
        {
            string badge;
            Vector4 textColor;
            if (pendingCount > 0)
            {
                badge = Loc.Tf("footer.saving", pendingCount);
                textColor = BazookaLensTheme.InfoText;
            }
            else if (lastError is not null)
            {
                badge = Loc.T("common.error");
                textColor = BazookaLensTheme.ErrorText;
            }
            else if (lastResult is not null && lastResult.OutputWidth > 0 && lastResult.OutputHeight > 0)
            {
                badge = RegionAspectPreset.FormatAspectRatio(lastResult.OutputWidth, lastResult.OutputHeight);
                textColor = lastResult.Recovery.HasWarnings ? BazookaLensTheme.WarningText : BazookaLensTheme.PrimaryText;
            }
            else
            {
                badge = Loc.T("footer.badge_last");
                textColor = BazookaLensTheme.MutedText;
            }

            var textSize = ImGui.CalcTextSize(badge);
            var center = min + ((max - min - textSize) * 0.5f);
            drawList.PushClipRect(min, max, true);
            drawList.AddText(center, ImGui.GetColorU32(textColor), badge);
            drawList.PopClipRect();
        }

        var borderColor = hovered && canOpenLoupe
            ? BazookaLensTheme.FrameBorder
            : lastError is not null
                ? BazookaLensTheme.ScaleAlpha(BazookaLensTheme.ErrorText, 0.65f)
                : lastResult is not null
                    ? BazookaLensTheme.ScaleAlpha(BazookaLensTheme.FrameBorder, 0.45f)
                    : BazookaLensTheme.SurfaceCardBorder;
        drawList.AddRect(min, max, ImGui.GetColorU32(borderColor), rounding, ImDrawFlags.None, MathF.Max(1f, uiScale));

        if (clicked && canOpenLoupe)
            openLoupeForEntry!(Guid.Empty);

        if (hovered && canOpenLoupe)
            ImGui.SetTooltip(Loc.T("footer.tooltip.loupe"));
    }

    private static (string Text, string Tooltip, Vector4 Color) ResolveStatusLine(
        int pendingCount,
        string? currentSavingFile,
        TransientActionFeedback? transientFeedback,
        CaptureUiState captureUiState,
        CaptureResult? lastResult)
    {
        if (pendingCount > 0)
        {
            var text = string.IsNullOrWhiteSpace(currentSavingFile)
                ? Loc.Tf("footer.saving", pendingCount)
                : Loc.Tf("footer.saving_file", pendingCount, currentSavingFile);
            return (text, text, BazookaLensTheme.InfoText);
        }

        if (transientFeedback is { } feedback)
        {
            return (
                feedback.Message,
                feedback.Message,
                feedback.IsError ? BazookaLensTheme.ErrorText : BazookaLensTheme.InfoText);
        }

        if (captureUiState.LastError is { } err)
            return (err, err, BazookaLensTheme.ErrorText);

        if (captureUiState.LastInfoMessage is { } info)
            return (info, info, BazookaLensTheme.InfoText);

        if (lastResult is not null)
        {
            var fileName = Path.GetFileName(lastResult.OutputPath);
            var sizePrefix = lastResult.OutputWidth > 0 && lastResult.OutputHeight > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{lastResult.OutputWidth}\u00D7{lastResult.OutputHeight} \u00B7 ")
                : string.Empty;
            var status = $"{sizePrefix}{fileName}";
            var detail = lastResult.OutputWidth > 0 && lastResult.OutputHeight > 0 && !string.IsNullOrEmpty(lastResult.CaptureSource)
                ? $"{lastResult.Message} ({lastResult.OutputWidth}\u00D7{lastResult.OutputHeight}, {lastResult.CaptureSource})\n{lastResult.OutputPath}"
                : $"{lastResult.Message}\n{lastResult.OutputPath}";
            var color = lastResult.Recovery.HasWarnings ? BazookaLensTheme.WarningText : BazookaLensTheme.SuccessText;
            return (status, detail, color);
        }

        return (Loc.T("footer.no_captures"), Loc.T("footer.no_captures_tooltip"), BazookaLensTheme.MutedText);
    }

    private static string SanitizeSingleLine(string text)
    {
        return text.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
