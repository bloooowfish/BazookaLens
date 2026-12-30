using System;
using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.Theme;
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
    private const float ProgressBarHeight = 5f;
    private const float ProgressBarRounding = 2.5f;
    private const float MinPillContentWidth = 260f;
    private const float MaxPillWidth = 560f;
    private const string StepSeparator = " \u203A ";

    private static readonly Vector2 PillPadding = new(14f, 10f);

    private readonly CaptureProgressState progressState;
    private readonly Func<bool> showProgressHud;
    private readonly Func<bool> showShutterFlash;
    private readonly Func<bool> showCompletionToast;
    private readonly Func<string?>? cancelShortcutLabelProvider;
    private readonly Func<ToastPosition> toastPositionProvider;
    private readonly Func<bool> showToastThumbnailProvider;
    private readonly Func<Guid, ImTextureID?>? toastThumbnailProvider;
    private readonly Func<bool>? isReShadeActiveProvider;
    private readonly Func<bool> reducedMotionProvider;
    private readonly CountdownController? countdownController;

    public CaptureFeedbackOverlayWindow(
        CaptureProgressState progressState,
        Func<bool> showProgressHud,
        Func<bool> showShutterFlash,
        Func<bool> showCompletionToast,
        Func<string?>? cancelShortcutLabelProvider = null,
        Func<ToastPosition>? toastPositionProvider = null,
        Func<bool>? showToastThumbnailProvider = null,
        Func<Guid, ImTextureID?>? toastThumbnailProvider = null,
        Func<bool>? isReShadeActiveProvider = null,
        Func<bool>? reducedMotionProvider = null,
        CountdownController? countdownController = null)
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
        this.toastPositionProvider = toastPositionProvider ?? (static () => ToastPosition.TopCenter);
        this.showToastThumbnailProvider = showToastThumbnailProvider ?? (static () => false);
        this.toastThumbnailProvider = toastThumbnailProvider;
        this.isReShadeActiveProvider = isReShadeActiveProvider;
        this.reducedMotionProvider = reducedMotionProvider ?? ReadShouldUseReducedMotion;
        this.countdownController = countdownController;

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
        var reducedMotion = this.reducedMotionProvider();
        if (this.showProgressHud() && (this.progressState.IsActive || this.countdownController is { IsActive: true }))
            return true;

        if (this.showShutterFlash() && ComputeShutterFlashAlpha(this.progressState.LastShutterFlashUtc, now, reducedMotion) > 0f)
            return true;

        if (this.showCompletionToast() && IsToastActive(this.progressState.ActiveToast, now, reducedMotion))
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
        var reducedMotion = this.reducedMotionProvider();
        var globalScale = BazookaLensTheme.UiScale;
        var viewportScale = CaptureFeedbackScalePolicy.ComputeViewportScale(viewportSize, snapshot);
        var fontWindowScale = CaptureFeedbackScalePolicy.ComputeFontWindowScale(viewportScale);
        var geometryScale = CaptureFeedbackScalePolicy.ComputeGeometryScale(viewportScale, globalScale);

        if (this.showShutterFlash())
        {
            var flashAlpha = ComputeShutterFlashAlpha(this.progressState.LastShutterFlashUtc, now, reducedMotion);
            if (flashAlpha > 0f)
                DrawShutterFlash(drawList, viewportPos, viewportSize, flashAlpha, geometryScale);
        }

        if (this.showProgressHud() && snapshot.IsActive)
        {
            var viewModel = CaptureProgressStepper.Build(
                snapshot,
                now,
                this.cancelShortcutLabelProvider?.Invoke(),
                this.isReShadeActiveProvider?.Invoke());
            DrawProgressHud(
                drawList,
                viewportPos,
                viewportSize,
                viewModel,
                fontWindowScale,
                geometryScale,
                reducedMotion);
            return;
        }

        if (!snapshot.IsActive && this.showProgressHud() && this.countdownController is { IsActive: true } countdown)
        {
            var cancelHint = FormatCancelHint(CaptureProgressStage.Idle, this.cancelShortcutLabelProvider?.Invoke());
            var countdownViewModel = new CaptureProgressViewModel(
                Steps: Array.Empty<CaptureProgressStep>(),
                Headline: FormatCountdownHeadline(countdown.RemainingSecondsCeil),
                Subtext: null,
                CancelHint: cancelHint,
                DeterminateProgress: countdown.ProgressFraction);
            DrawProgressHud(
                drawList,
                viewportPos,
                viewportSize,
                countdownViewModel,
                fontWindowScale: 1f,
                geometryScale: globalScale,
                reducedMotion);
            return;
        }

        if (!snapshot.IsActive && this.showCompletionToast() && this.progressState.ActiveToast is { } toast)
        {
            var toastAlpha = ComputeToastAlpha(toast, now, reducedMotion);
            if (toastAlpha > 0f)
            {
                ImTextureID? thumbnailHandle = null;
                if (this.showToastThumbnailProvider() &&
                    toast.HistoryEntryId is { } entryId &&
                    this.toastThumbnailProvider is not null)
                {
                    thumbnailHandle = this.toastThumbnailProvider(entryId);
                }

                this.DrawCompletionToast(
                    drawList,
                    viewportPos,
                    viewportSize,
                    toast,
                    toastAlpha,
                    this.toastPositionProvider(),
                    globalScale,
                    thumbnailHandle);
            }
        }
    }

    internal static float ComputeHudScale(Vector2 viewportSize, CaptureProgressSnapshot snapshot)
    {
        return CaptureFeedbackScalePolicy.ComputeViewportScale(viewportSize, snapshot);
    }

    internal static float ComputeShutterFlashAlpha(DateTimeOffset? flashUtc, DateTimeOffset nowUtc, bool reducedMotion = false)
    {
        if (reducedMotion || flashUtc is null)
            return 0f;

        var elapsedMs = (nowUtc - flashUtc.Value).TotalMilliseconds;
        if (elapsedMs < 0d || elapsedMs >= ShutterFlashDurationMs)
            return 0f;

        var t = (float)(elapsedMs / ShutterFlashDurationMs);
        var oneMinusT = 1f - t;
        return oneMinusT * oneMinusT * ShutterFlashMaxAlpha;
    }

    internal static float ComputeToastAlpha(CaptureToastNotification? toast, DateTimeOffset nowUtc, bool reducedMotion = false)
    {
        if (toast is null)
            return 0f;

        var durationMs = toast.Duration.TotalMilliseconds;
        if (durationMs <= 0d)
            return 0f;

        var elapsedMs = (nowUtc - toast.CreatedUtc).TotalMilliseconds;
        if (elapsedMs < 0d || elapsedMs >= durationMs)
            return 0f;

        if (reducedMotion)
            return 1f;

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
        return CaptureProgressStepper.FormatHeadline(snapshot, nowUtc);
    }

    internal static string? FormatProgressSubtext(CaptureProgressSnapshot snapshot)
    {
        return CaptureProgressStepper.FormatSubtext(snapshot);
    }

    internal static string? FormatCancelHint(CaptureProgressStage stage, string? shortcutLabel)
    {
        return CaptureProgressStepper.FormatCancelHint(stage, shortcutLabel);
    }

    internal static string FormatCountdownHeadline(int remainingSecondsCeil)
    {
        var secs = Math.Max(1, remainingSecondsCeil);
        return Loc.Tf("feedback.countdown", secs);
    }

    private static bool ReadShouldUseReducedMotion()
    {
        return PluginServices.PluginInterface?.UiBuilder?.ShouldUseReducedMotion ?? false;
    }

    private static bool IsToastActive(CaptureToastNotification? toast, DateTimeOffset nowUtc, bool reducedMotion)
    {
        if (toast is null || toast.Duration <= TimeSpan.Zero)
            return false;

        return ComputeToastAlpha(toast, nowUtc, reducedMotion) > 0f || nowUtc == toast.CreatedUtc;
    }

    private static void DrawShutterFlash(
        ImDrawListPtr drawList,
        Vector2 viewportPos,
        Vector2 viewportSize,
        float flashAlpha,
        float geometryScale)
    {
        var viewportMax = viewportPos + viewportSize;
        drawList.AddRectFilled(viewportPos, viewportMax, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, flashAlpha)));

        var borderAlpha = Math.Min(0.85f, flashAlpha * 2.5f);
        var borderThickness = ShutterFlashBorderThickness * geometryScale;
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
        CaptureProgressViewModel viewModel,
        float fontWindowScale,
        float geometryScale,
        bool reducedMotion)
    {
        var scaledPadding = PillPadding * geometryScale;
        var scaledRounding = BazookaLensTheme.HudPillRounding * geometryScale;
        var scaledBarHeight = ProgressBarHeight * geometryScale;
        var scaledBarRounding = ProgressBarRounding * geometryScale;
        var scaledTopMargin = TopHudMarginY * geometryScale;
        var borderThickness = MathF.Max(1f, geometryScale);
        var maxPillWidth = Math.Clamp(viewportSize.X - (48f * geometryScale), 220f * geometryScale, MaxPillWidth * geometryScale);
        var maxContentWidth = MathF.Max(140f * geometryScale, maxPillWidth - (scaledPadding.X * 2f));
        var minContentWidth = MathF.Min(MinPillContentWidth * geometryScale, maxContentWidth);

        // SetWindowFontScale receives viewportScale ONLY (ImGui already applies GlobalScale to fonts).
        ImGui.SetWindowFontScale(fontWindowScale);
        try
        {
            var font = ImGui.GetFont();
            var fontSize = ImGui.GetFontSize();
            var stepperFontSize = fontSize * 0.88f;
            var hasStepper = viewModel.Steps.Count > 0;
            var stepperWidth = hasStepper ? MeasureStepperWidth(viewModel.Steps, stepperFontSize, fontSize) : 0f;
            var stepperHeight = hasStepper ? MathF.Ceiling(stepperFontSize) : 0f;

            var headlineSize = MeasureText(viewModel.Headline, maxContentWidth);
            var subtextSize = viewModel.Subtext is not null ? MeasureText(viewModel.Subtext, maxContentWidth) : Vector2.Zero;
            var cancelHintSize = viewModel.CancelHint is not null ? MeasureText(viewModel.CancelHint, maxContentWidth) : Vector2.Zero;
            var desiredWidth = MathF.Ceiling(MathF.Max(
                MathF.Max(stepperWidth, headlineSize.X),
                MathF.Max(subtextSize.X, cancelHintSize.X))) + (4f * geometryScale);
            var contentWidth = Math.Clamp(desiredWidth, minContentWidth, maxContentWidth);
            if (contentWidth < maxContentWidth)
            {
                headlineSize = MeasureText(viewModel.Headline, contentWidth);
                subtextSize = viewModel.Subtext is not null ? MeasureText(viewModel.Subtext, contentWidth) : Vector2.Zero;
                cancelHintSize = viewModel.CancelHint is not null ? MeasureText(viewModel.CancelHint, contentWidth) : Vector2.Zero;
            }

            var headlineHeight = MathF.Ceiling(headlineSize.Y);
            var subtextHeight = viewModel.Subtext is not null ? MathF.Ceiling(subtextSize.Y) : 0f;
            var cancelHintHeight = viewModel.CancelHint is not null ? MathF.Ceiling(cancelHintSize.Y) : 0f;
            var pillWidth = contentWidth + (scaledPadding.X * 2f);

            var gapAfterStepper = 4f * geometryScale;
            var gapAfterHeadline = 6f * geometryScale;
            var gapAfterProgressBar = 6f * geometryScale;
            var gapBeforeCancelHint = 4f * geometryScale;
            var bottomSafetyMargin = 2f * geometryScale;

            var pillHeight = (scaledPadding.Y * 2f)
                + (hasStepper ? stepperHeight + gapAfterStepper : 0f)
                + headlineHeight
                + gapAfterHeadline
                + scaledBarHeight
                + bottomSafetyMargin;
            if (viewModel.Subtext is not null)
                pillHeight += gapAfterProgressBar + subtextHeight;
            if (viewModel.CancelHint is not null)
                pillHeight += (viewModel.Subtext is not null ? gapBeforeCancelHint : gapAfterProgressBar) + cancelHintHeight;

            var pillMin = new Vector2(
                viewportPos.X + ((viewportSize.X - pillWidth) * 0.5f),
                viewportPos.Y + scaledTopMargin);
            var pillMax = pillMin + new Vector2(pillWidth, pillHeight);

            drawList.AddRectFilled(pillMin, pillMax, ImGui.GetColorU32(BazookaLensTheme.PillFill), scaledRounding);
            drawList.AddRect(pillMin, pillMax, ImGui.GetColorU32(BazookaLensTheme.ProgressBorder), scaledRounding, ImDrawFlags.None, borderThickness);

            drawList.PushClipRect(pillMin, pillMax, true);

            var cursor = pillMin + scaledPadding;
            if (hasStepper)
            {
                DrawStepperRow(drawList, font, stepperFontSize, fontSize, cursor, viewModel.Steps);
                cursor.Y += stepperHeight + gapAfterStepper;
            }

            drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(BazookaLensTheme.PrimaryText), viewModel.Headline, contentWidth);

            cursor.Y += headlineHeight + gapAfterHeadline;
            var barMin = cursor;
            var barMax = barMin + new Vector2(contentWidth, scaledBarHeight);
            DrawProgressBar(drawList, barMin, barMax, viewModel.DeterminateProgress, scaledBarRounding, reducedMotion);

            if (viewModel.Subtext is not null)
            {
                cursor.Y += scaledBarHeight + gapAfterProgressBar;
                drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(BazookaLensTheme.MutedText), viewModel.Subtext, contentWidth);
            }

            if (viewModel.CancelHint is not null)
            {
                cursor.Y += viewModel.Subtext is not null
                    ? subtextHeight + gapBeforeCancelHint
                    : scaledBarHeight + gapAfterProgressBar;
                var hintColor = BazookaLensTheme.ScaleAlpha(BazookaLensTheme.MutedText, 0.85f);
                drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(hintColor), viewModel.CancelHint, contentWidth);
            }

            drawList.PopClipRect();
        }
        finally
        {
            ImGui.SetWindowFontScale(1f);
        }
    }

    private static float MeasureStepperWidth(
        System.Collections.Generic.IReadOnlyList<CaptureProgressStep> steps,
        float stepperFontSize,
        float baseFontSize)
    {
        if (steps.Count == 0 || baseFontSize <= 0f)
            return 0f;

        var scaleRatio = stepperFontSize / baseFontSize;
        var sepWidth = ImGui.CalcTextSize(StepSeparator).X * scaleRatio;
        var total = 0f;
        for (var i = 0; i < steps.Count; i++)
        {
            if (i > 0)
                total += sepWidth;
            total += ImGui.CalcTextSize(steps[i].Label).X * scaleRatio;
        }

        return total;
    }

    private static void DrawStepperRow(
        ImDrawListPtr drawList,
        ImFontPtr font,
        float stepperFontSize,
        float baseFontSize,
        Vector2 startPos,
        System.Collections.Generic.IReadOnlyList<CaptureProgressStep> steps)
    {
        var scaleRatio = baseFontSize > 0f ? stepperFontSize / baseFontSize : 1f;
        var sepWidth = ImGui.CalcTextSize(StepSeparator).X * scaleRatio;
        var sepColor = ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.MutedText, 0.45f));
        var x = startPos.X;

        for (var i = 0; i < steps.Count; i++)
        {
            if (i > 0)
            {
                drawList.AddText(font, stepperFontSize, new Vector2(x, startPos.Y), sepColor, StepSeparator);
                x += sepWidth;
            }

            var step = steps[i];
            var stepColorVec = step.Status switch
            {
                CaptureStepStatus.Active => BazookaLensTheme.FrameBorder,
                CaptureStepStatus.Completed => BazookaLensTheme.SuccessText,
                _ => BazookaLensTheme.ScaleAlpha(BazookaLensTheme.MutedText, 0.50f),
            };
            drawList.AddText(font, stepperFontSize, new Vector2(x, startPos.Y), ImGui.GetColorU32(stepColorVec), step.Label);
            x += ImGui.CalcTextSize(step.Label).X * scaleRatio;
        }
    }

    private static void DrawProgressBar(
        ImDrawListPtr drawList,
        Vector2 barMin,
        Vector2 barMax,
        float? determinateProgress,
        float barRounding,
        bool reducedMotion)
    {
        drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(BazookaLensTheme.ProgressTrack), barRounding);

        var barWidth = barMax.X - barMin.X;
        if (barWidth <= 0f)
            return;

        var fillColor = ImGui.GetColorU32(BazookaLensTheme.ProgressFill);
        if (determinateProgress is { } fraction)
        {
            var clamped = Math.Clamp(fraction, 0f, 1f);
            if (clamped > 0f)
            {
                var fillMax = new Vector2(barMin.X + (barWidth * clamped), barMax.Y);
                drawList.AddRectFilled(barMin, fillMax, fillColor, barRounding);
            }

            return;
        }

        if (reducedMotion)
        {
            var subtleFill = ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.ProgressFill, 0.55f));
            drawList.AddRectFilled(barMin, barMax, subtleFill, barRounding);
            return;
        }

        var phase = (float)((ImGui.GetTime() * 1.15d) % 1.0d);
        var segmentWidth = barWidth * 0.34f;
        var segmentStart = barMin.X + ((barWidth + segmentWidth) * phase) - segmentWidth;
        var clampedStart = MathF.Max(barMin.X, segmentStart);
        var clampedEnd = MathF.Min(barMax.X, segmentStart + segmentWidth);
        if (clampedEnd > clampedStart)
        {
            drawList.AddRectFilled(
                new Vector2(clampedStart, barMin.Y),
                new Vector2(clampedEnd, barMax.Y),
                fillColor,
                barRounding);
        }
    }

    private void DrawCompletionToast(
        ImDrawListPtr drawList,
        Vector2 viewportPos,
        Vector2 viewportSize,
        CaptureToastNotification toast,
        float alpha,
        ToastPosition position,
        float globalScale,
        ImTextureID? thumbnailHandle)
    {
        var accentBase = toast.Kind switch
        {
            CaptureToastKind.Success => BazookaLensTheme.SuccessText,
            CaptureToastKind.Warning => BazookaLensTheme.WarningText,
            CaptureToastKind.Error => BazookaLensTheme.ErrorText,
            CaptureToastKind.Info => BazookaLensTheme.InfoText,
            _ => BazookaLensTheme.SuccessText,
        };

        var fillColor = BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PillFill, alpha);
        var borderColor = BazookaLensTheme.ScaleAlpha(accentBase with { W = 0.78f }, alpha);
        var accentColor = BazookaLensTheme.ScaleAlpha(accentBase, alpha);
        var titleColor = BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PrimaryText, alpha);
        var detailColor = BazookaLensTheme.ScaleAlpha(BazookaLensTheme.MutedText, alpha);

        var includeThumbnail = thumbnailHandle.HasValue;
        var maxContentWidth = ToastLayoutPolicy.ComputeMaxContentWidth(viewportSize.X, globalScale, includeThumbnail);
        var font = ImGui.GetFont();
        var fontSize = ImGui.GetFontSize();

        var hasTitle = !string.IsNullOrWhiteSpace(toast.Title);
        var hasDetail = !string.IsNullOrWhiteSpace(toast.Detail);
        var titleSize = hasTitle ? MeasureText(toast.Title, maxContentWidth) : Vector2.Zero;
        var detailSize = hasDetail ? MeasureText(toast.Detail, maxContentWidth) : Vector2.Zero;

        var desiredWidth = MathF.Ceiling(MathF.Max(titleSize.X, detailSize.X));
        var contentWidth = ToastLayoutPolicy.ComputeContentWidth(desiredWidth, maxContentWidth, globalScale);
        if (contentWidth < maxContentWidth)
        {
            titleSize = hasTitle ? MeasureText(toast.Title, contentWidth) : Vector2.Zero;
            detailSize = hasDetail ? MeasureText(toast.Detail, contentWidth) : Vector2.Zero;
        }

        var titleHeight = hasTitle ? MathF.Ceiling(titleSize.Y) : 0f;
        var detailHeight = hasDetail ? MathF.Ceiling(detailSize.Y) : 0f;

        var layout = ToastLayoutPolicy.ComputeLayout(
            viewportPos,
            viewportSize,
            position,
            globalScale,
            contentWidth,
            titleHeight,
            detailHeight,
            hasTitle,
            hasDetail,
            fontSize,
            includeThumbnail);

        drawList.AddRectFilled(layout.PillMin, layout.PillMax, ImGui.GetColorU32(fillColor), layout.Rounding);
        drawList.AddRect(layout.PillMin, layout.PillMax, ImGui.GetColorU32(borderColor), layout.Rounding, ImDrawFlags.None, layout.BorderThickness);

        if (layout.AccentMax.Y > layout.AccentMin.Y)
            drawList.AddRectFilled(layout.AccentMin, layout.AccentMax, ImGui.GetColorU32(accentColor), 2f * globalScale);

        drawList.PushClipRect(layout.PillMin, layout.PillMax, true);

        if (thumbnailHandle is { } handle && layout.ThumbnailMin is { } thumbMin && layout.ThumbnailSize is { } thumbSize)
        {
            var thumbMax = thumbMin + thumbSize;
            drawList.AddImage(
                handle,
                thumbMin,
                thumbMax,
                Vector2.Zero,
                Vector2.One,
                ImGui.GetColorU32(new Vector4(1f, 1f, 1f, alpha)));
            drawList.AddRect(
                thumbMin,
                thumbMax,
                ImGui.GetColorU32(BazookaLensTheme.ScaleAlpha(BazookaLensTheme.PillBorder, alpha)),
                BazookaLensTheme.Scaled(2f, globalScale),
                ImDrawFlags.None,
                MathF.Max(1f, globalScale));
        }

        var cursor = layout.TextStart;
        var textGap = ToastLayoutPolicy.LogicalTextGap * MathF.Max(0.5f, globalScale);
        if (hasTitle)
        {
            drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(titleColor), toast.Title, layout.TextWrapWidth);
            cursor.Y += titleHeight + textGap;
        }

        if (hasDetail)
            drawList.AddText(font, fontSize, cursor, ImGui.GetColorU32(detailColor), toast.Detail, layout.TextWrapWidth);

        drawList.PopClipRect();
    }

    private static Vector2 MeasureText(string text, float wrapWidth)
    {
        if (string.IsNullOrEmpty(text))
            return Vector2.Zero;

        return ImGui.CalcTextSize(text, false, wrapWidth);
    }
}
