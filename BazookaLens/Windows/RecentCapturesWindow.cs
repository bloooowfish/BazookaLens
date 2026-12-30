using System;
using System.Globalization;
using System.IO;
using System.Numerics;

using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class RecentCapturesWindow : Window, IDisposable
{
    private static readonly Vector2 InitialWindowSize = new(760f, 520f);
    private static readonly Vector2 MinWindowSize = new(420f, 340f);
    private static readonly Vector2 MaxWindowSize = new(1280f, 960f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureHistoryService historyService;
    private readonly CaptureOutputActions outputActions;
    private readonly Action<Guid> openLoupeForEntry;

    private Guid? pendingDeleteEntryId;
    private bool pushedWindowChrome;

    public RecentCapturesWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureHistoryService historyService,
        CaptureOutputActions outputActions,
        Action<Guid> openLoupeForEntry)
        : base("Recent Captures###BazookaLensRecentCaptures", ImGuiWindowFlags.None, forceMainWindow: true)
    {
        this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        this.ownUiSuppressionController = ownUiSuppressionController ?? throw new ArgumentNullException(nameof(ownUiSuppressionController));
        this.historyService = historyService ?? throw new ArgumentNullException(nameof(historyService));
        this.outputActions = outputActions ?? throw new ArgumentNullException(nameof(outputActions));
        this.openLoupeForEntry = openLoupeForEntry ?? throw new ArgumentNullException(nameof(openLoupeForEntry));

        this.Size = InitialWindowSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = MinWindowSize,
            MaximumSize = MaxWindowSize,
        };
    }

    public void Dispose()
    {
    }

    public override void OnClose()
    {
        this.pendingDeleteEntryId = null;
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed;
    }

    public override void PreDraw()
    {
        BazookaLensTheme.PushWindowChrome(BazookaLensTheme.UiScale);
        this.pushedWindowChrome = true;
    }

    public override void PostDraw()
    {
        if (!this.pushedWindowChrome)
            return;

        BazookaLensTheme.PopWindowChrome();
        this.pushedWindowChrome = false;
    }

    public override void Draw()
    {
        var uiScale = BazookaLensTheme.UiScale;
        var entries = this.historyService.GetEntries();

        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            string.Create(CultureInfo.InvariantCulture, $"Session History ({entries.Count} / {CaptureHistoryService.MaxEntries})"));

        if (this.outputActions.GetActiveFeedback() is { } feedback)
        {
            ImGui.SameLine();
            ImGui.TextColored(
                feedback.IsError ? BazookaLensTheme.ErrorText : BazookaLensTheme.InfoText,
                $"| {feedback.Message}");
        }

        ImGui.Separator();

        if (entries.Count == 0)
        {
            ImGui.Spacing();
            ImGui.Spacing();
            ImGui.TextColored(BazookaLensTheme.PrimaryText, "No screenshots captured in this session yet.");
            ImGui.TextColored(BazookaLensTheme.MutedText, "Take a shot to see up to 8 recent captures with 320px thumbnails and 100% focus loupe.");
            return;
        }

        var availWidth = MathF.Max(200f, ImGui.GetContentRegionAvail().X);
        var columns = availWidth >= BazookaLensTheme.Scaled(720f, uiScale)
            ? 4
            : availWidth >= BazookaLensTheme.Scaled(500f, uiScale)
                ? 3
                : 2;
        var spacing = BazookaLensTheme.Scaled(8f, uiScale);
        var cardWidth = MathF.Max(BazookaLensTheme.Scaled(150f, uiScale), (availWidth - (spacing * (columns - 1))) / columns);
        var thumbHeight = MathF.Max(BazookaLensTheme.Scaled(84f, uiScale), cardWidth * (9f / 16f));

        if (!ImGui.BeginChild("##RecentCapturesGrid", Vector2.Zero, false))
        {
            ImGui.EndChild();
            return;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var col = i % columns;
            if (col > 0)
                ImGui.SameLine(0f, spacing);

            this.DrawEntryCard(entries[i], cardWidth, thumbHeight, uiScale);
        }

        ImGui.EndChild();
    }

    internal static string FormatFileSize(long bytes)
    {
        if (bytes <= 0)
            return "0 B";
        if (bytes < 1024)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        if (bytes < 1024 * 1024)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB");
        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.##} MB");
    }

    internal static Vector2 ComputeAspectFitSize(Vector2 boxSize, float imageWidth, float imageHeight)
    {
        if (boxSize.X <= 0f || boxSize.Y <= 0f || imageWidth <= 0f || imageHeight <= 0f)
            return Vector2.Zero;

        var scale = MathF.Min(boxSize.X / imageWidth, boxSize.Y / imageHeight);
        return new Vector2(MathF.Max(1f, imageWidth * scale), MathF.Max(1f, imageHeight * scale));
    }

    private void DrawEntryCard(CaptureHistoryEntry entry, float cardWidth, float thumbHeight, float uiScale)
    {
        ImGui.PushID(entry.Id.ToString("N"));
        try
        {
            var existsOnDisk = this.historyService.ExistsOnDisk(entry.Id);
            var hasRaw = !string.IsNullOrWhiteSpace(entry.RawFilePath);
            var cardPadding = BazookaLensTheme.Scaled(6f, uiScale);
            var captionHeight = ImGui.GetTextLineHeight();
            var buttonRowHeight = ImGui.GetFrameHeight();
            var rowGap = BazookaLensTheme.Scaled(5f, uiScale);
            var cardHeight = (cardPadding * 2f) + thumbHeight + rowGap + captionHeight + rowGap + buttonRowHeight + BazookaLensTheme.Scaled(2f, uiScale);

            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, BazookaLensTheme.Scaled(BazookaLensTheme.CardRounding, uiScale));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(cardPadding, cardPadding));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, BazookaLensTheme.SurfaceCardFill);
            ImGui.PushStyleColor(ImGuiCol.Border, existsOnDisk ? BazookaLensTheme.SurfaceCardBorder : BazookaLensTheme.ScaleAlpha(BazookaLensTheme.WarningText, 0.45f));

            var opened = ImGui.BeginChild("##Card", new Vector2(cardWidth, cardHeight), true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            if (opened)
            {
                var innerWidth = MathF.Max(40f, ImGui.GetContentRegionAvail().X);
                var thumbSlotSize = new Vector2(innerWidth, thumbHeight);
                this.DrawThumbnailSlot(entry, thumbSlotSize, existsOnDisk, hasRaw, uiScale);

                // Compact caption: WxH · Format · Size
                var formatLabel = FormatName(entry.Format);
                var caption = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{entry.Width}\u00D7{entry.Height} \u00B7 {formatLabel} \u00B7 {FormatFileSize(entry.FileSizeBytes)}");
                var captionPos = ImGui.GetCursorScreenPos();
                var captionColor = existsOnDisk ? BazookaLensTheme.PrimaryText : BazookaLensTheme.MutedText;
                var drawList = ImGui.GetWindowDrawList();
                drawList.PushClipRect(captionPos, captionPos + new Vector2(innerWidth, captionHeight + 2f), true);
                drawList.AddText(captionPos, ImGui.GetColorU32(captionColor), caption);
                drawList.PopClipRect();
                ImGui.Dummy(new Vector2(innerWidth, captionHeight));

                // Single crisp icon action row (zero horizontal clipping at 4 columns).
                var btnSize = new Vector2(buttonRowHeight, buttonRowHeight);
                if (this.pendingDeleteEntryId == entry.Id)
                {
                    var halfSpacing = ImGui.GetStyle().ItemSpacing.X;
                    var confirmWidth = MathF.Max(36f, (innerWidth - halfSpacing) * 0.5f);
                    ImGui.PushStyleColor(ImGuiCol.Button, BazookaLensTheme.DangerPrimary);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, BazookaLensTheme.DangerHovered);
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, BazookaLensTheme.DangerActive);
                    if (ImGui.Button(existsOnDisk ? "Delete##ActDelConfirm" : "Remove##ActDelConfirm", new Vector2(confirmWidth, buttonRowHeight)))
                    {
                        this.pendingDeleteEntryId = null;
                        this.historyService.RemoveEntry(entry.Id, deleteFilesFromDisk: existsOnDisk);
                    }
                    ImGui.PopStyleColor(3);

                    ImGui.SameLine();
                    if (ImGui.Button("Cancel##ActDelCancel", new Vector2(confirmWidth, buttonRowHeight)))
                        this.pendingDeleteEntryId = null;
                }
                else
                {
                    var rowStartScreen = ImGui.GetCursorScreenPos();
                    ImGui.BeginDisabled(!existsOnDisk);
                    if (ImGuiComponents.IconButton("ActLoupe", FontAwesomeIcon.SearchPlus, btnSize))
                        this.openLoupeForEntry(entry.Id);
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Inspect at 100% in Focus Loupe");

                    ImGui.SameLine();
                    if (ImGuiComponents.IconButton("ActCopy", FontAwesomeIcon.Copy, btnSize))
                        this.outputActions.CopyFile(entry.FilePath);
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Copy saved file to clipboard (CF_HDROP)");

                    ImGui.SameLine();
                    var shareBusy = this.outputActions.IsExportingShareJpg;
                    var shareDisabled = !existsOnDisk || shareBusy || !this.outputActions.CanExportShareJpg;
                    if (shareDisabled && existsOnDisk)
                        ImGui.BeginDisabled();
                    if (ImGuiComponents.IconButton("ActShare", shareBusy ? FontAwesomeIcon.Spinner : FontAwesomeIcon.ShareAlt, btnSize))
                        this.outputActions.StartShareJpgExport(entry.FilePath);
                    if (shareDisabled && existsOnDisk)
                        ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip($"Export resized {this.configuration.ShareJpgMaxEdge}px JPEG and copy image to clipboard");
                    ImGui.EndDisabled();

                    ImGui.SameLine();
                    if (ImGuiComponents.IconButton("ActFolder", FontAwesomeIcon.FolderOpen, btnSize))
                        this.outputActions.OpenFolderSelectingFile(entry.FilePath);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Open folder and select screenshot in Explorer");

                    var trashX = rowStartScreen.X + innerWidth - btnSize.X;
                    if (trashX > ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X)
                        ImGui.SetCursorScreenPos(new Vector2(trashX, rowStartScreen.Y));
                    else
                        ImGui.SameLine();

                    if (ImGuiComponents.IconButton("ActDel", FontAwesomeIcon.Trash, btnSize))
                        this.pendingDeleteEntryId = entry.Id;
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip(existsOnDisk
                            ? "Delete screenshot (and companion RAW/Share files) from disk"
                            : "Remove missing entry from session history");
                    }
                }
            }

            ImGui.EndChild();
            ImGui.PopStyleColor(2);
            ImGui.PopStyleVar(2);
        }
        finally
        {
            ImGui.PopID();
        }
    }

    private void DrawThumbnailSlot(
        CaptureHistoryEntry entry,
        Vector2 slotSize,
        bool existsOnDisk,
        bool hasRaw,
        float uiScale)
    {
        var min = ImGui.GetCursorScreenPos();
        var max = min + slotSize;
        var drawList = ImGui.GetWindowDrawList();
        var rounding = BazookaLensTheme.Scaled(BazookaLensTheme.ButtonRounding, uiScale);

        drawList.AddRectFilled(min, max, ImGui.GetColorU32(BazookaLensTheme.PanelFill), rounding);

        var clicked = ImGui.InvisibleButton("##ThumbHit", slotSize);
        var hovered = ImGui.IsItemHovered();

        if (this.historyService.TryGetThumbnailHandle(entry.Id, out var handle, out var texSize) &&
            texSize.X > 0f && texSize.Y > 0f)
        {
            var fitSize = ComputeAspectFitSize(slotSize, texSize.X, texSize.Y);
            var imgMin = min + ((slotSize - fitSize) * 0.5f);
            var imgMax = imgMin + fitSize;
            var tint = existsOnDisk ? Vector4.One : new Vector4(0.65f, 0.65f, 0.65f, 0.35f);
            drawList.AddImage(handle, imgMin, imgMax, Vector2.Zero, Vector2.One, ImGui.GetColorU32(tint));
        }
        else
        {
            var placeholder = string.Create(CultureInfo.InvariantCulture, $"{entry.Width}\u00D7{entry.Height}");
            var textSize = ImGui.CalcTextSize(placeholder);
            var textPos = min + ((slotSize - textSize) * 0.5f);
            var placeholderColor = existsOnDisk ? BazookaLensTheme.MutedText : BazookaLensTheme.ScaleAlpha(BazookaLensTheme.MutedText, 0.45f);
            drawList.PushClipRect(min, max, true);
            drawList.AddText(textPos, ImGui.GetColorU32(placeholderColor), placeholder);
            drawList.PopClipRect();
        }

        var borderColor = hovered && existsOnDisk
            ? BazookaLensTheme.FrameBorder
            : existsOnDisk
                ? BazookaLensTheme.SurfaceCardBorder
                : BazookaLensTheme.ScaleAlpha(BazookaLensTheme.WarningText, 0.55f);
        drawList.AddRect(min, max, ImGui.GetColorU32(borderColor), rounding, ImDrawFlags.None, MathF.Max(1f, uiScale));

        // Top-right [RAW] badge when companion before-effects raw file exists.
        if (hasRaw)
        {
            const string rawBadge = "RAW";
            var badgePad = BazookaLensTheme.Scaled(new Vector2(5f, 2f), uiScale);
            var badgeTextSize = ImGui.CalcTextSize(rawBadge);
            var badgeSize = badgeTextSize + (badgePad * 2f);
            var badgeMin = new Vector2(max.X - badgeSize.X - BazookaLensTheme.Scaled(4f, uiScale), min.Y + BazookaLensTheme.Scaled(4f, uiScale));
            var badgeMax = badgeMin + badgeSize;
            drawList.AddRectFilled(badgeMin, badgeMax, ImGui.GetColorU32(BazookaLensTheme.PillFill), BazookaLensTheme.Scaled(3f, uiScale));
            drawList.AddRect(badgeMin, badgeMax, ImGui.GetColorU32(BazookaLensTheme.InfoText), BazookaLensTheme.Scaled(3f, uiScale));
            drawList.AddText(badgeMin + badgePad, ImGui.GetColorU32(BazookaLensTheme.InfoText), rawBadge);
        }

        // Centered dimmed "Missing" indicator if file was externally deleted.
        if (!existsOnDisk)
        {
            const string missingBadge = "Missing on disk";
            var badgePad = BazookaLensTheme.Scaled(new Vector2(6f, 3f), uiScale);
            var badgeTextSize = ImGui.CalcTextSize(missingBadge);
            var badgeSize = badgeTextSize + (badgePad * 2f);
            var badgeMin = min + ((slotSize - badgeSize) * 0.5f);
            var badgeMax = badgeMin + badgeSize;
            drawList.AddRectFilled(badgeMin, badgeMax, ImGui.GetColorU32(BazookaLensTheme.PillFill), BazookaLensTheme.Scaled(4f, uiScale));
            drawList.AddRect(badgeMin, badgeMax, ImGui.GetColorU32(BazookaLensTheme.WarningText), BazookaLensTheme.Scaled(4f, uiScale));
            drawList.AddText(badgeMin + badgePad, ImGui.GetColorU32(BazookaLensTheme.WarningText), missingBadge);
        }

        if (clicked && existsOnDisk)
            this.openLoupeForEntry(entry.Id);

        if (hovered)
            DrawEntryTooltip(entry, existsOnDisk, hasRaw);
    }

    private static void DrawEntryTooltip(CaptureHistoryEntry entry, bool existsOnDisk, bool hasRaw)
    {
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(Path.GetFileName(entry.FilePath));
        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{entry.Width}\u00D7{entry.Height} \u00B7 {FormatName(entry.Format)} \u00B7 {FormatFileSize(entry.FileSizeBytes)}"));

        if (!string.IsNullOrWhiteSpace(entry.PresetName))
            ImGui.TextColored(BazookaLensTheme.InfoText, $"Preset: {entry.PresetName}");

        if (hasRaw)
            ImGui.TextColored(BazookaLensTheme.InfoText, $"[RAW] {Path.GetFileName(entry.RawFilePath)}");

        ImGui.TextColored(
            BazookaLensTheme.MutedText,
            entry.CapturedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));

        if (!existsOnDisk)
            ImGui.TextColored(BazookaLensTheme.WarningText, "File was moved or deleted externally.");
        else
            ImGui.TextColored(BazookaLensTheme.SectionTitleText, "Click to inspect at 100% in Focus Loupe");

        ImGui.EndTooltip();
    }

    private static string FormatName(CaptureImageFormat format)
    {
        return format switch
        {
            CaptureImageFormat.Jpeg => "JPEG",
            CaptureImageFormat.Bmp => "BMP",
            _ => "PNG",
        };
    }
}
