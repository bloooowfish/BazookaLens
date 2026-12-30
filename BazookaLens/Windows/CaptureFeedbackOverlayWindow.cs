using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using BazookaLens.Capture;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class CaptureFeedbackOverlayWindow : Window, IDisposable
{
    private const double ShutterFlashDurationMs = 220d;
    private const float ShutterFlashMaxAlpha = 0.26f;
    private const float ShutterFlashBorderThickness = 4f;

    private const double ToastFadeInMs = 120d;
    private const double ToastFadeOutMs = 400d;

    private const float TopHudMarginY = 18f;
    private const float PillRounding = 8f;
    private const float ProgressBarHeight = 5f;
    private const float ProgressBarRounding = 2.5f;
    private const float MinPillContentWidth = 260f;
    private const float MaxPillWidth = 560f;
    private const float ToastAccentWidth = 4f;
    private const float ToastAccentGap = 10f;

    private static readonly Vector2 PillPadding = new(14f, 10f);
    private static readonly Vector4 PillFillColor = new(12f / 255f, 14f / 255f, 18f / 255f, 0.88f);
    private static readonly Vector4 ProgressBorderColor = new(0.18f, 0.80f, 1.0f, 0.72f);
    private static readonly Vector4 ProgressTrackColor = new(1f, 1f, 1f, 0.14f);
    private static readonly Vector4 ProgressFillColor = new(0.18f, 0.80f, 1.0f, 0.92f);
    private static readonly Vector4 PrimaryTextColor = new(0.96f, 0.98f, 1.0f, 1f);
    private static readonly Vector4 SubtextColor = new(0.76f, 0.82f, 0.90f, 0.95f);

    private static readonly Vector4 ToastSuccessColor = new(0.28f, 0.86f, 0.54f, 1f);
    private static readonly Vector4 ToastWarningColor = new(0.98f, 0.72f, 0.24f, 1f);
    private static readonly Vector4 ToastErrorColor = new(0.96f, 0.34f, 0.34f, 1f);
    private static readonly Vector4 ToastInfoColor = new(0.42f, 0.78f, 0.96f, 1f);
    private static readonly Vector4 CancelHintColor = new(0.62f, 0.70f, 0.80f, 0.90f);

    private readonly CaptureProgressState progressState;
    private readonly Func<bool> showProgressHud;
    private readonly Func<bool> showShutterFlash;
    private readonly Func<bool> showCompletionToast;
    private readonly Func<string?>? cancelShortcutLabelProvider;

    public CaptureFeedbackOverlayWindow(
        CaptureProgressState progressState,
        Func<bool> showProgressHud,
        Func<bool> showShutterFlash,
        Func<bool> showCompletionToast,
        Func<string?>? cancelShortcutLabelProvider = null)
        : base(
            "Bazooka Lens Capture Feedback###BazookaLensCaptureFeedback",
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoInputs |
            ImGuiWindowFlags.NoNav |
            ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoBackground,
            forceMainWindow: true)
    {
        this.progressState = progressState ?? throw new ArgumentNullException(nameof(progressState));
        this.showProgressHud = showProgressHud ?? throw new ArgumentNullException(nameof(showProgressHud));
        this.showShutterFlash = showShutterFlash ?? throw new ArgumentNullException(nameof(showShutterFlash));
        this.showCompletionToast = showCompletionToast ?? throw new ArgumentNullException(nameof(showCompletionToast));
        this.cancelShortcutLabelProvider = cancelShortcutLabelProvider;

        this.ShowCloseButton = false;
        this.RespectCloseHotkey = false;
        this.AllowClickthrough = true;
        this.IsClickthrough = true;
        this.DisableFadeInFadeOut = true;
        this.DisableWindowSounds = true;
        this.IsOpen = true;
    }

    public void Dispose()
    {
    }

    public override bool DrawConditions()
    {
        if (this.progressState.HideHudForCleanCapture)
            return false;

        var now = DateTimeOffset.UtcNow;
        if (this.showProgressHud() && this.progressState.IsActive)
            return true;

        if (this.showShutterFlash() && ComputeShutterFlashAlpha(this.progressState.LastShutterFlashUtc, now) > 0f)
            return true;

        if (this.showCompletionToast() && IsToastActive(this.progressState.ActiveToast, now))
            return true;

        return false;
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(viewport.Size, ImGuiCond.Always);
    }

    public override void Draw()
    {
        var snapshot = this.progressState.GetSnapshot();
        if (snapshot.HideHudForCleanCapture)
            return;

        var viewport = ImGui.GetMainViewport();
        var viewportPos = viewport.Pos;
        var viewportSize = viewport.Size;
        if (viewportSize.X <= 0f || viewportSize.Y <= 0f)
            return;

        var now = DateTimeOffset.UtcNow;
        var drawList = ImGui.GetForegroundDrawList(viewport);
        var hudScale = ComputeHudScale(viewportSize, snapshot);

        if (this.showShutterFlash())
        {
            var flashAlpha = ComputeShutterFlashAlpha(this.progressState.LastShutterFlashUtc, now);
            if (flashAlpha > 0f)
                DrawShutterFlash(drawList, viewportPos, viewportSize, flashAlpha, hudScale);
        }

        if (this.showProgressHud() && snapshot.IsActive)
        {
            var cancelHint = FormatCancelHint(snapshot.Stage, this.cancelShortcutLabelProvider?.Invoke());
            DrawProgressHud(drawList, viewportPos, viewportSize, snapshot, now, hudScale, cancelHint);
            return;
        }

        if (!snapshot.IsActive && this.showCompletionToast() && this.progressState.ActiveToast is { } toast)
        {
            var toastAlpha = ComputeToastAlpha(toast, now);
            if (toastAlpha > 0f)
                DrawCompletionToast(drawList, viewportPos, viewportSize, toast, toastAlpha);
        }
    }

    internal static float ComputeHudScale(Vector2 viewportSize, CaptureProgressSnapshot snapshot)
    {
        if (!snapshot.IsActive ||
            snapshot.OriginalWidth <= 0 ||
            snapshot.OriginalHeight <= 0 ||
            viewportSize.X <= 0f ||
            viewportSize.Y <= 0f)
        {
            return 1f;
        }

        var scaleX = viewportSize.X / snapshot.OriginalWidth;
        var scaleY = viewportSize.Y / snapshot.OriginalHeight;
        return Math.Clamp(MathF.Min(scaleX, scaleY), 1f, 4f);
    }

    internal static float ComputeShutterFlashAlpha(DateTimeOffset? flashUtc, DateTimeOffset nowUtc)
    {
        if (flashUtc is null)
            return 0f;

        var elapsedMs = (nowUtc - flashUtc.Value).TotalMilliseconds;
        if (elapsedMs < 0d || elapsedMs >= ShutterFlashDurationMs)
            return 0f;

        var t = (float)(elapsedMs / ShutterFlashDurationMs);
        var oneMinusT = 1f - t;
        return oneMinusT * oneMinusT * ShutterFlashMaxAlpha;
    }

    internal static float ComputeToastAlpha(CaptureToastNotification? toast, DateTimeOffset nowUtc)
    {
        if (toast is null)
            return 0f;

        var durationMs = toast.Duration.TotalMilliseconds;
        if (durationMs <= 0d)
            return 0f;

        var elapsedMs = (nowUtc - toast.CreatedUtc).TotalMilliseconds;
        if (elapsedMs < 0d || elapsedMs >= durationMs)
            return 0f;

        var fadeInMs = durationMs >= ToastFadeInMs + ToastFadeOutMs
            ? ToastFadeInMs
            : Math.Min(ToastFadeInMs, durationMs * 0.25d);
        var fadeOutMs = durationMs >= ToastFadeInMs + ToastFadeOutMs
            ? ToastFadeOutMs
            : Math.Min(ToastFadeOutMs, durationMs - fadeInMs);

        if (fadeInMs > 0d && elapsedMs < fadeInMs)
            return (float)(elapsedMs / fadeInMs);

        var remainingMs = durationMs - elapsedMs;
        if (fadeOutMs > 0d && remainingMs < fadeOutMs)
            return (float)(remainingMs / fadeOutMs);

        return 1f;
    }

    internal static string FormatProgressHeadline(CaptureProgressSnapshot snapshot, DateTimeOffset nowUtc)
    {
        var stageStart = snapshot.StageStartedUtc != default ? snapshot.StageStartedUtc : snapshot.StartedUtc;
        var elapsedSeconds = stageStart == default ? 0d : Math.Max(0d, (nowUtc - stageStart).TotalSeconds);
        var elapsed = elapsedSeconds.ToString("0.0", CultureInfo.InvariantCulture);

        return snapshot.Stage switch
        {
            CaptureProgressStage.ResizingTarget =>
                $"Bazooka Lens \u00B7 Resizing to {snapshot.TargetWidth}x{snapshot.TargetHeight}... ({elapsed}s)",
            CaptureProgressStage.WaitingForReShadeReload =>
                $"Bazooka Lens \u00B7 Loading ReShade... ({elapsed}s)",
            CaptureProgressStage.WaitingForDofFocus =>
                $"Bazooka Lens \u00B7 Waiting for {(string.IsNullOrWhiteSpace(snapshot.ActiveDofName) ? "DOF" : snapshot.ActiveDofName)} focus ({elapsed}s)",
            CaptureProgressStage.WaitingForFallbackFrames =>
                $"Bazooka Lens \u00B7 Settling ReShade (fallback) ({elapsed}s)",
            CaptureProgressStage.WaitingForExtraFrames =>
                $"Bazooka Lens \u00B7 Additional delay ({elapsed}s)",
            CaptureProgressStage.CapturingCleanFrame =>
                "Bazooka Lens \u00B7 Capturing clean frame...",
            CaptureProgressStage.RestoringResolution =>
                $"Bazooka Lens \u00B7 Restoring {snapshot.OriginalWidth}x{snapshot.OriginalHeight}... ({elapsed}s)",
            CaptureProgressStage.WaitingForReShadeRecovery =>
                $"Bazooka Lens \u00B7 Restoring ReShade... ({elapsed}s)",
            CaptureProgressStage.SavingImage =>
                $"Bazooka Lens \u00B7 Saving image... ({elapsed}s)",
            _ =>
                $"Bazooka Lens \u00B7 Capturing... ({elapsed}s)",
        };
    }

    internal static string? FormatProgressSubtext(CaptureProgressSnapshot snapshot)
    {
        switch (snapshot.Stage)
        {
            case CaptureProgressStage.WaitingForReShadeReload:
            case CaptureProgressStage.WaitingForReShadeRecovery:
            {
                var parts = new List<string>(2);
                if (!string.IsNullOrWhiteSpace(snapshot.PresetName))
                    parts.Add(snapshot.PresetName.Trim());

                if (snapshot.PreviousReloadDuration is { } prev && prev > TimeSpan.Zero)
                {
                    var prevSeconds = prev.TotalSeconds;
                    var prevText = prevSeconds >= 1d
                        ? Math.Round(prevSeconds).ToString("0", CultureInfo.InvariantCulture)
                        : prevSeconds.ToString("0.0", CultureInfo.InvariantCulture);
                    parts.Add($"prev ~{prevText}s");
                }

                return parts.Count > 0 ? string.Join(" \u00B7 ", parts) : NormalizeDetailText(snapshot.DetailText);
            }

            case CaptureProgressStage.WaitingForDofFocus:
            case CaptureProgressStage.WaitingForFallbackFrames:
            case CaptureProgressStage.WaitingForExtraFrames:
            {
                var parts = new List<string>(3);
                if (snapshot.TargetFrames > 0)
                {
                    var currentFrames = Math.Max(0, snapshot.CurrentFrames);
                    parts.Add($"{currentFrames} / {snapshot.TargetFrames} frames");

                    if (snapshot.MeasuredFps > 0.5d && snapshot.TargetFrames > currentFrames)
                    {
                        var etaSeconds = (snapshot.TargetFrames - currentFrames) / snapshot.MeasuredFps;
                        var etaText = etaSeconds >= 10d
                            ? Math.Round(etaSeconds).ToString("0", CultureInfo.InvariantCulture)
                            : etaSeconds.ToString("0.0", CultureInfo.InvariantCulture);
                        parts.Add($"~{etaText}s left");
                    }
                }

                if (snapshot.Stage == CaptureProgressStage.WaitingForDofFocus && snapshot.MeasuredFocus is { } focus)
                {
                    var stableSamples = snapshot.RequiredStableSamples > 0
                        ? Math.Min(snapshot.StableSamples, snapshot.RequiredStableSamples)
                        : snapshot.StableSamples;
                    var focusStatus = snapshot.RequiredStableSamples > 0 && stableSamples > 0
                        ? $"(locking {stableSamples}/{snapshot.RequiredStableSamples})"
                        : "(converging)";
                    parts.Add($"focus {focus.ToString("0.0000", CultureInfo.InvariantCulture)} {focusStatus}");
                }

                return parts.Count > 0 ? string.Join(" \u00B7 ", parts) : NormalizeDetailText(snapshot.DetailText);
            }

            default:
                return NormalizeDetailText(snapshot.DetailText);
        }
    }

    internal static string? FormatCancelHint(CaptureProgressStage stage, string? shortcutLabel)
    {
        if (string.IsNullOrWhiteSpace(shortcutLabel))
            return null;

        return stage is CaptureProgressStage.Idle
            or CaptureProgressStage.ResizingTarget
            or CaptureProgressStage.WaitingForReShadeReload
            or CaptureProgressStage.WaitingForDofFocus
            or CaptureProgressStage.WaitingForFallbackFrames
            or CaptureProgressStage.WaitingForExtraFrames
            ? $"Press {shortcutLabel.Trim()} again to cancel"
            : null;
    }

    private static bool IsToastActive(CaptureToastNotification? toast, DateTimeOffset nowUtc)
    {
        if (toast is null || toast.Duration <= TimeSpan.Zero)
            return false;

        return ComputeToastAlpha(toast, nowUtc) > 0f || nowUtc == toast.CreatedUtc;
    }

    private static string? NormalizeDetailText(string? detailText)
    {
        return string.IsNullOrWhiteSpace(detailText) ? null : detailText.Trim();
    }

    private static void DrawShutterFlash(ImDrawListPtr drawList, Vector2 viewportPos, Vector2 viewportSize, float flashAlpha, float hudScale)
    {
        var viewportMax = viewportPos + viewportSize;
        drawList.AddRectFilled(viewportPos, viewportMax, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, flashAlpha)));

        var borderAlpha = Math.Min(0.85f, flashAlpha * 2.5f);
        var borderThickness = ShutterFlashBorderThickness * hudScale;
        var halfThickness = borderThickness * 0.5f;
        var borderMin = viewportPos + new Vector2(halfThickness, halfThickness);
        var borderMax = viewportMax - new Vector2(halfThickness, halfThickness);
        if (borderMax.X > borderMin.X && borderMax.Y > borderMin.Y)
        {
            drawList.AddRect(
                borderMin,
                borderMax,
                ImGui.GetColorU32(new Vector4(1f, 1f, 1f, borderAlpha)),
                0f,
                ImDrawFlags.None,
                borderThickness);
        }
    }

    private static void DrawProgressHud(
        ImDrawListPtr drawList,
        Vector2 viewportPos,
        Vector2 viewportSize,
        CaptureProgressSnapshot snapshot,
        DateTimeOffset nowUtc,
        float hudScale,
        string? cancelHint = null)
    {
        var headline = FormatProgressHeadline(snapshot, nowUtc);
        var subtext = FormatProgressSubtext(snapshot);
        var scaledPadding = PillPadding * hudScale;
        var scaledRounding = PillRounding * hudScale;
        var scaledBarHeight = ProgressBarHeight * hudScale;
        var scaledBarRounding = ProgressBarRounding * hudScale;
        var scaledTopMargin = TopHudMarginY * hudScale;
        var borderThickness = MathF.Max(1f, hudScale);
        var maxPillWidth = Math.Clamp(viewportSize.X - (48f * hudScale), 220f * hudScale, MaxPillWidth * hudScale);
        var maxContentWidth = Math.Max(140f * hudScale, maxPillWidth - (scaledPadding.X * 2f));
        var minContentWidth = Math.Min(MinPillContentWidth * hudScale, maxContentWidth);

        var wrapWidth = maxContentWidth;
        ImGui.SetWindowFontScale(hudScale);
        try
        {
            var font = ImGui.GetFont();
            var fontSize = ImGui.GetFontSize();

            var headlineSize = MeasureText(headline, wrapWidth);
            var subtextSize = subtext is not null ? MeasureText(subtext, wrapWidth) : Vector2.Zero;
            var cancelHintSize = cancelHint is not null ? MeasureText(cancelHint, wrapWidth) : Vector2.Zero;
            var desiredWidth = MathF.Ceiling(Math.Max(headlineSize.X, Math.Max(subtextSize.X, cancelHintSize.X))) + (4f * hudScale);
            var contentWidth = Math.Clamp(desiredWidth, minContentWidth, maxContentWidth);
            if (contentWidth < wrapWidth)
            {
                headlineSize = MeasureText(headline, contentWidth);
                subtextSize = subtext is not null ? MeasureText(subtext, contentWidth) : Vector2.Zero;
                cancelHintSize = cancelHint is not null ? MeasureText(cancelHint, contentWidth) : Vector2.Zero;
            }

            var headlineHeight = MathF.Ceiling(headlineSize.Y);
            var subtextHeight = subtext is not null ? MathF.Ceiling(subtextSize.Y) : 0f;
            var cancelHintHeight = cancelHint is not null ? MathF.Ceiling(cancelHintSize.Y) : 0f;
            var pillWidth = contentWidth + (scaledPadding.X * 2f);

            var gapAfterHeadline = 6f * hudScale;
            var gapAfterProgressBar = 6f * hudScale;
            var gapBeforeCancelHint = 4f * hudScale;
            var bottomSafetyMargin = 2f * hudScale;
            var pillHeight = (scaledPadding.Y * 2f) + headlineHeight + gapAfterHeadline + scaledBarHeight + bottomSafetyMargin;
            if (subtext is not null)
                pillHeight += gapAfterProgressBar + subtextHeight;
            if (cancelHint is not null)
                pillHeight += (subtext is not null ? gapBeforeCancelHint : gapAfterProgressBar) + cancelHintHeight;

            var pillMin = new Vector2(
                viewportPos.X + ((viewportSize.X - pillWidth) * 0.5f),
                viewportPos.Y + scaledTopMargin);
            var pillMax = pillMin + new Vector2(pillWidth, pillHeight);

            drawList.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(PillFillColor), scaledRounding);
            drawList.AddRect(pillMin, pillMax, ImGui.GetColorU32(ProgressBorderColor), scaledRounding, ImDrawFlags.None, borderThickness);

            drawList.PushClipRect(pillMin, pillMax, true);

            var cursor = pillMin + scaledPadding;
            drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(PrimaryTextColor), headline, contentWidth);

            cursor.Y += headlineHeight + gapAfterHeadline;
            var barMin = cursor;
            var barMax = barMin + new Vector2(contentWidth, scaledBarHeight);
            DrawProgressBar(drawList, barMin, barMax, snapshot, scaledBarRounding);

            if (subtext is not null)
            {
                cursor.Y += scaledBarHeight + gapAfterProgressBar;
                drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(SubtextColor), subtext, contentWidth);
            }

            if (cancelHint is not null)
            {
                cursor.Y += subtext is not null
                    ? subtextHeight + gapBeforeCancelHint
                    : scaledBarHeight + gapAfterProgressBar;
                drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(CancelHintColor), cancelHint, contentWidth);
            }

            drawList.PopClipRect();
        }
        finally
        {
            ImGui.SetWindowFontScale(1f);
        }
    }

    private static void DrawProgressBar(ImDrawListPtr drawList, Vector2 barMin, Vector2 barMax, CaptureProgressSnapshot snapshot, float barRounding)
    {
        drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(ProgressTrackColor), barRounding);

        var barWidth = barMax.X - barMin.X;
        if (barWidth <= 0f)
            return;

        var fillColor = ImGui.GetColorU32(ProgressFillColor);
        var isDeterminate = snapshot.TargetFrames > 0 && snapshot.Stage is
            CaptureProgressStage.WaitingForDofFocus or
            CaptureProgressStage.WaitingForFallbackFrames or
            CaptureProgressStage.WaitingForExtraFrames;

        if (isDeterminate)
        {
            var fraction = Math.Clamp(snapshot.CurrentFrames / (float)snapshot.TargetFrames, 0f, 1f);
            if (fraction > 0f)
            {
                var fillMax = new Vector2(barMin.X + (barWidth * fraction), barMax.Y);
                drawList.AddRectFilled(barMin, fillMax, fillColor, barRounding);
            }

            return;
        }

        var phase = (float)((ImGui.GetTime() * 1.15d) % 1.0d);
        var segmentWidth = barWidth * 0.34f;
        var segmentStart = barMin.X + ((barWidth + segmentWidth) * phase) - segmentWidth;
        var clampedStart = Math.Max(barMin.X, segmentStart);
        var clampedEnd = Math.Min(barMax.X, segmentStart + segmentWidth);
        if (clampedEnd > clampedStart)
        {
            drawList.AddRectFilled(
                new Vector2(clampedStart, barMin.Y),
                new Vector2(clampedEnd, barMax.Y),
                fillColor,
                barRounding);
        }
    }

    private static void DrawCompletionToast(
        ImDrawListPtr drawList,
        Vector2 viewportPos,
        Vector2 viewportSize,
        CaptureToastNotification toast,
        float alpha)
    {
        var accentBase = toast.Kind switch
        {
            CaptureToastKind.Success => ToastSuccessColor,
            CaptureToastKind.Warning => ToastWarningColor,
            CaptureToastKind.Error => ToastErrorColor,
            CaptureToastKind.Info => ToastInfoColor,
            _ => ToastSuccessColor,
        };

        var fillColor = ScaleAlpha(PillFillColor, alpha);
        var borderColor = ScaleAlpha(accentBase with { W = 0.78f }, alpha);
        var accentColor = ScaleAlpha(accentBase, alpha);
        var titleColor = ScaleAlpha(PrimaryTextColor, alpha);
        var detailColor = ScaleAlpha(SubtextColor, alpha);

        var maxPillWidth = Math.Clamp(viewportSize.X - 48f, 220f, MaxPillWidth);
        var leftInset = PillPadding.X + ToastAccentWidth + ToastAccentGap;
        var maxContentWidth = Math.Max(140f, maxPillWidth - leftInset - PillPadding.X);
        var minContentWidth = Math.Min(MinPillContentWidth, maxContentWidth);

        var font = ImGui.GetFont();
        var fontSize = ImGui.GetFontSize();

        var hasTitle = !string.IsNullOrWhiteSpace(toast.Title);
        var hasDetail = !string.IsNullOrWhiteSpace(toast.Detail);
        var titleSize = hasTitle ? MeasureText(toast.Title, maxContentWidth) : Vector2.Zero;
        var detailSize = hasDetail ? MeasureText(toast.Detail, maxContentWidth) : Vector2.Zero;

        var desiredWidth = MathF.Ceiling(Math.Max(titleSize.X, detailSize.X)) + 4f;
        var contentWidth = Math.Clamp(desiredWidth, minContentWidth, maxContentWidth);
        if (contentWidth < maxContentWidth)
        {
            titleSize = hasTitle ? MeasureText(toast.Title, contentWidth) : Vector2.Zero;
            detailSize = hasDetail ? MeasureText(toast.Detail, contentWidth) : Vector2.Zero;
        }

        var titleHeight = hasTitle ? MathF.Ceiling(titleSize.Y) : 0f;
        var detailHeight = hasDetail ? MathF.Ceiling(detailSize.Y) : 0f;
        var pillWidth = leftInset + contentWidth + PillPadding.X;

        const float textGap = 3f;
        const float bottomSafetyMargin = 2f;
        var bodyHeight = titleHeight + detailHeight + (hasTitle && hasDetail ? textGap : 0f);
        var pillHeight = (PillPadding.Y * 2f) + Math.Max(fontSize, bodyHeight) + bottomSafetyMargin;

        var pillMin = new Vector2(
            viewportPos.X + ((viewportSize.X - pillWidth) * 0.5f),
            viewportPos.Y + TopHudMarginY);
        var pillMax = pillMin + new Vector2(pillWidth, pillHeight);

        drawList.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(fillColor), PillRounding);
        drawList.AddRect(pillMin, pillMax, ImGui.GetColorU32(borderColor), PillRounding, ImDrawFlags.None, 1f);

        var accentMin = new Vector2(pillMin.X + PillPadding.X, pillMin.Y + 8f);
        var accentMax = new Vector2(accentMin.X + ToastAccentWidth, pillMax.Y - 8f);
        if (accentMax.Y > accentMin.Y)
            drawList.AddRectFilled(accentMin, accentMax, ImGui.GetColorU32(accentColor), 2f);

        drawList.PushClipRect(pillMin, pillMax, true);

        var cursor = new Vector2(pillMin.X + leftInset, pillMin.Y + PillPadding.Y);
        if (hasTitle)
        {
            drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(titleColor), toast.Title, contentWidth);
            cursor.Y += titleHeight + textGap;
        }

        if (hasDetail)
            drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(detailColor), toast.Detail, contentWidth);

        drawList.PopClipRect();
    }

    private static Vector2 MeasureText(string text, float wrapWidth)
    {
        if (string.IsNullOrEmpty(text))
            return Vector2.Zero;

        return ImGui.CalcTextSize(text, false, wrapWidth);
    }

    private static Vector4 ScaleAlpha(Vector4 color, float alpha)
    {
        return color with { W = Math.Clamp(color.W * alpha, 0f, 1f) };
    }
}
