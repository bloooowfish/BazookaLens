using System.Numerics;
using BazookaLens.Capture;
using BazookaLens.UI;
using BazookaLens.UI.Actions;
using BazookaLens.UI.State;
using BazookaLens.UI.Theme;

namespace BazookaLens.Tests;

public sealed class CaptureDraftStateTests
{
    [Fact]
    public void ScaleDraftValidatesCommitsAndSyncsWithoutTouchingRuntime()
    {
        var config = new Configuration { Scale = 2.0, SaveDirectory = Path.GetTempPath() };
        var pathService = new CapturePathService(() => config.SaveDirectory);
        var uiState = new CaptureUiState();
        var draft = new CaptureDraftState(config, pathService);
        var saveCount = 0;

        Assert.Equal("2.00", draft.CustomScaleText);
        Assert.Null(draft.ScaleError);

        draft.CustomScaleText = "3.50";
        Assert.False(draft.ValidateScaleDraft(maxSafeScale: 2.13, uiState));
        Assert.True(uiState.HasInvalidScaleDraft);
        Assert.NotNull(draft.ScaleError);

        Assert.False(draft.TryCommitScaleDraft(config, maxSafeScale: 2.13, uiState, () => saveCount++));
        Assert.Equal(2.0, config.Scale);
        Assert.Equal(0, saveCount);

        draft.CustomScaleText = "2.13";
        Assert.True(draft.TryCommitScaleDraft(config, maxSafeScale: 2.13, uiState, () => saveCount++));
        Assert.Equal(2.13, config.Scale, precision: 4);
        Assert.Equal("2.13", draft.CustomScaleText);
        Assert.False(uiState.HasInvalidScaleDraft);
        Assert.False(draft.IsScaleDraftDirty);
        Assert.Null(draft.ScaleError);
        Assert.Equal(1, saveCount);
    }

    [Fact]
    public void SavePathDraftCommitsHandlesErrorsRevertsAndResetsToDefault()
    {
        var defaultDir = Path.Combine(Path.GetTempPath(), "BazookaLensDefaultTest");
        var customDir = Path.Combine(Path.GetTempPath(), "BazookaLensCustomTest");
        var config = new Configuration { SaveDirectory = null };
        var pathService = new CapturePathService(() => config.SaveDirectory ?? defaultDir);
        var draft = new CaptureDraftState(config, pathService, defaultDirectoryProvider: () => defaultDir);
        var saveCount = 0;

        draft.SavePathDraft = customDir;
        draft.MarkSavePathEdited();
        var ensured = new List<string>();
        Assert.True(draft.CommitSavePathDraft(config, pathService, ensured.Add, () => saveCount++));
        Assert.Equal(customDir, config.SaveDirectory);
        Assert.Single(ensured, customDir);
        Assert.Null(draft.SavePathError);
        Assert.False(draft.IsSavePathDraftDirty);
        Assert.Equal(1, saveCount);

        draft.SavePathDraft = "Z:\\BadPath";
        draft.MarkSavePathEdited();
        Assert.False(draft.CommitSavePathDraft(
            config,
            pathService,
            _ => throw new IOException("Access denied"),
            () => saveCount++));
        Assert.Equal("Access denied", draft.SavePathError);
        Assert.Equal(customDir, config.SaveDirectory);

        draft.RevertSavePathDraft(config, pathService);
        Assert.Equal(customDir, draft.SavePathDraft);
        Assert.Null(draft.SavePathError);
        Assert.False(draft.IsSavePathDraftDirty);

        draft.UseDefaultSavePath(config, pathService, () => saveCount++);
        Assert.Null(config.SaveDirectory);
        Assert.Equal(defaultDir, draft.SavePathDraft);
        Assert.Equal(2, saveCount);
    }

    [Fact]
    public void RegionGridAndExtraWaitDraftsClampAndCommit()
    {
        var config = new Configuration { SaveDirectory = Path.GetTempPath() };
        var pathService = new CapturePathService(() => config.SaveDirectory);
        var draft = new CaptureDraftState(config, pathService);
        var saveCount = 0;

        draft.RegionDraftX = 1800;
        draft.RegionDraftY = 950;
        draft.RegionDraftW = 600;
        draft.RegionDraftH = 400;
        draft.MarkRegionEdited();
        var committedRegion = draft.CommitRegionDraft(config, 1920, 1080, () => saveCount++);
        Assert.Equal(new CaptureRegion(1320, 680, 600, 400), committedRegion);
        Assert.Equal(committedRegion, config.Region);
        Assert.True(config.RegionEnabled);
        Assert.False(draft.IsRegionDraftDirty);

        draft.GridRowsDraft = 99;
        draft.GridColumnsDraft = 0;
        draft.MarkGridEdited();
        draft.CommitGridDraft(config, () => saveCount++);
        Assert.Equal(24, config.GridRows);
        Assert.Equal(1, config.GridColumns);

        draft.ExtraWaitFramesDraft = 99999;
        draft.MarkExtraWaitEdited();
        draft.CommitExtraWaitDraft(config, () => saveCount++);
        Assert.Equal(3600, config.ExtraWaitFrames);

        draft.ResetExtraWait(config, () => saveCount++);
        Assert.Equal(0, config.ExtraWaitFrames);
        Assert.Equal(0, draft.ExtraWaitFramesDraft);
        Assert.Equal(4, saveCount);
    }

    [Fact]
    public void CommitPendingDraftsBeforeShootAndWindowCloseResetsWorkCleanly()
    {
        var defaultDir = Path.Combine(Path.GetTempPath(), "BazookaLensShootDraftDefault");
        var config = new Configuration { Scale = 2.0, RegionEnabled = true, Region = new CaptureRegion(0, 0, 800, 600) };
        var pathService = new CapturePathService(() => config.SaveDirectory ?? defaultDir);
        var uiState = new CaptureUiState();
        var draft = new CaptureDraftState(config, pathService, defaultDirectoryProvider: () => defaultDir);
        var saveCount = 0;

        draft.CustomScaleText = "1.50";
        draft.RegionDraftX = 100;
        draft.RegionDraftY = 50;
        draft.RegionDraftW = 500;
        draft.RegionDraftH = 400;
        draft.MarkRegionEdited();
        draft.GridRowsDraft = 5;
        draft.GridColumnsDraft = 6;
        draft.MarkGridEdited();
        draft.ExtraWaitFramesDraft = 12;
        draft.MarkExtraWaitEdited();

        draft.CommitPendingDraftsBeforeShoot(
            config,
            pathService,
            uiState,
            viewportWidth: 1920,
            viewportHeight: 1080,
            maxSafeScale: 4.0,
            ensureDirectory: _ => { },
            saveConfiguration: () => saveCount++);

        Assert.Equal(1.50, config.Scale, precision: 4);
        Assert.Equal(new CaptureRegion(100, 50, 500, 400), config.Region);
        Assert.Equal(5, config.GridRows);
        Assert.Equal(6, config.GridColumns);
        Assert.Equal(12, config.ExtraWaitFrames);
        Assert.True(saveCount >= 4);

        // Invalid main draft resets cleanly on Main close.
        draft.CustomScaleText = "bad";
        draft.ValidateScaleDraft(4.0, uiState);
        Assert.True(uiState.HasInvalidScaleDraft);
        draft.ResetMainWindowDraftsOnClose(config, uiState);
        Assert.False(uiState.HasInvalidScaleDraft);
        Assert.Equal("1.50", draft.CustomScaleText);
        Assert.Null(draft.ScaleError);

        // Save path error resets cleanly on Settings close.
        draft.SavePathDraft = "bad";
        draft.SavePathError = "Invalid path";
        draft.ResetSettingsWindowDraftsOnClose(config, pathService);
        Assert.Null(draft.SavePathError);
        Assert.Equal(defaultDir, draft.SavePathDraft);
    }

    [Fact]
    public void TextInputFocusTrackerAggregatesAcrossMainAndSettingsWindows()
    {
        var uiState = new CaptureUiState();
        var tracker = new TextInputFocusTracker(uiState);

        Assert.False(uiState.IsTextInputActive);
        Assert.False(tracker.IsAnyTextInputActive);

        tracker.ReportSourceActive(TextInputFocusTracker.SettingsWindowSource, true);
        Assert.True(uiState.IsTextInputActive);

        // Main reporting false must NOT clobber Settings being active.
        tracker.ReportSourceActive(TextInputFocusTracker.MainWindowSource, false);
        Assert.True(uiState.IsTextInputActive);
        Assert.True(tracker.IsAnyTextInputActive);

        tracker.ClearSource(TextInputFocusTracker.SettingsWindowSource);
        Assert.False(uiState.IsTextInputActive);
        Assert.False(tracker.IsAnyTextInputActive);

        tracker.ReportSourceActive(TextInputFocusTracker.MainWindowSource, true);
        tracker.ReportSourceActive(TextInputFocusTracker.SettingsWindowSource, true);
        Assert.True(uiState.IsTextInputActive);

        tracker.ClearAll();
        Assert.False(uiState.IsTextInputActive);
    }

    [Fact]
    public void OutputActionsFormatsExplorerSelectArgumentsAndExpiresTransientFeedback()
    {
        Assert.Equal(
            "/select,\"D:\\Shots\\ffxiv_001.png\"",
            CaptureOutputActions.BuildExplorerSelectArguments(@"D:\Shots\ffxiv_001.png"));

        var pathService = new CapturePathService(() => Path.GetTempPath());
        var actions = new CaptureOutputActions(pathService);
        var t0 = new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

        actions.SetFeedback("Copied file.", isError: false, nowUtc: t0);
        var active = actions.GetActiveFeedback(t0.AddSeconds(2));
        Assert.NotNull(active);
        Assert.Equal("Copied file.", active!.Value.Message);
        Assert.False(active.Value.IsError);

        Assert.Null(actions.GetActiveFeedback(t0.AddSeconds(5)));
    }

    [Fact]
    public void SharedThemeColorConversionsAndPureScalingWorkWithoutImGuiContext()
    {
        var whiteHalf = BazookaLensTheme.ColorFromRgba(0xFFFFFFFFu, 0.5f);
        Assert.Equal(1f, whiteHalf.X, precision: 4);
        Assert.Equal(1f, whiteHalf.Y, precision: 4);
        Assert.Equal(1f, whiteHalf.Z, precision: 4);
        Assert.Equal(0.5f, whiteHalf.W, precision: 4);

        var cyan = BazookaLensTheme.ColorFromRgba(0x1ACCF0FFu, 0.75f);
        Assert.Equal(0x1Au / 255f, cyan.X, precision: 4);
        Assert.Equal(0xCCu / 255f, cyan.Y, precision: 4);
        Assert.Equal(0xF0u / 255f, cyan.Z, precision: 4);
        Assert.Equal(0.75f, cyan.W, precision: 4);

        var roundTrip = BazookaLensTheme.RgbaFromColor(new Vector4(1f, 0.5f, 0f, 1f));
        Assert.Equal(0xFF8000FFu, roundTrip);

        Assert.Equal(BazookaLensTheme.FooterHeight * 1.5f, BazookaLensTheme.Scaled(BazookaLensTheme.FooterHeight, 1.5f), precision: 4);
        Assert.Equal(BazookaLensTheme.FooterHeight * 0.5f, BazookaLensTheme.Scaled(BazookaLensTheme.FooterHeight, 0.1f), precision: 4);
        Assert.Equal(new Vector2(150f, 75f), BazookaLensTheme.Scaled(new Vector2(100f, 50f), 1.5f));
    }

    [Fact]
    public void TargetLongEdgeAndFileNameTemplateDraftsCommitResetAndSyncAllFromProfile()
    {
        var config = new Configuration { SaveDirectory = Path.GetTempPath() };
        var pathService = new CapturePathService(() => config.SaveDirectory);
        var uiState = new CaptureUiState();
        var draft = new CaptureDraftState(config, pathService);
        var saveCount = 0;

        draft.TargetLongEdgeDraft = 99999;
        draft.MarkTargetLongEdgeEdited();
        draft.CommitTargetLongEdgeDraft(config, () => saveCount++);
        Assert.Equal(8192, config.TargetLongEdge);
        Assert.Equal(8192, draft.TargetLongEdgeDraft);
        Assert.False(draft.IsTargetLongEdgeDraftDirty);

        draft.FileNameTemplateDraft = "  {date}_{zone}_{w}x{h}  ";
        draft.MarkFileNameTemplateEdited();
        draft.CommitFileNameTemplateDraft(config, () => saveCount++);
        Assert.Equal("{date}_{zone}_{w}x{h}", config.FileNameTemplate);
        Assert.Equal("{date}_{zone}_{w}x{h}", draft.FileNameTemplateDraft);
        Assert.False(draft.IsFileNameTemplateDraftDirty);

        draft.ResetFileNameTemplate(config, () => saveCount++);
        Assert.Equal(CapturePathTemplate.DefaultTemplate, config.FileNameTemplate);
        Assert.Equal(3, saveCount);

        // SyncAllFromConfiguration updates all drafts after applying a profile.
        config.Scale = 1.75;
        config.TargetLongEdge = 5120;
        config.Region = new CaptureRegion(100, 200, 600, 500);
        config.GridRows = 6;
        config.GridColumns = 8;
        draft.SyncAllFromConfiguration(config, uiState);

        Assert.Equal("1.75", draft.CustomScaleText);
        Assert.Equal(5120, draft.TargetLongEdgeDraft);
        Assert.Equal(100, draft.RegionDraftX);
        Assert.Equal(6, draft.GridRowsDraft);
        Assert.Equal(8, draft.GridColumnsDraft);
    }

    [Fact]
    public void MiniViewfinderStateTransitionsIntoAndOutOfCountdownDisplayMode()
    {
        var state = new MiniViewfinderState();
        var t0 = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(
            MiniBarDisplayMode.Countdown,
            state.Update(latestResult: null, isCapturing: true, isCountdownActive: true, t0));
        Assert.Equal(MiniBarDisplayMode.Countdown, state.DisplayMode);

        Assert.Equal(
            MiniBarDisplayMode.Idle,
            state.Update(latestResult: null, isCapturing: false, isCountdownActive: false, t0.AddSeconds(1)));
        Assert.Equal(MiniBarDisplayMode.Idle, state.DisplayMode);
    }
}
