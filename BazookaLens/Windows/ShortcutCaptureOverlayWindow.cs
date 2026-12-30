using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BazookaLens.Localization;
using BazookaLens.UI;
using BazookaLens.UI.Theme;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class ShortcutCaptureOverlayWindow : Window, IDisposable
{
    private static readonly Vector2 LogicalPanelSize = new(420f, 215f);
    private static readonly Vector2 LogicalPanelPadding = new(18f, 16f);

    private readonly Configuration configuration;
    private readonly OwnUiSuppressionController ownUiSuppressionController;
    private readonly CaptureUiState captureUiState;
    private readonly HashSet<VirtualKey> previousPressedKeys = [];
    private ShortcutCaptureState captureState = new();
    private string? error;

    public ShortcutCaptureOverlayWindow(
        Configuration configuration,
        OwnUiSuppressionController ownUiSuppressionController,
        CaptureUiState captureUiState)
        : base(
            "Bazooka Lens Shortcut Overlay###BazookaLensShortcutOverlay",
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoBackground,
            forceMainWindow: true)
    {
        this.configuration = configuration;
        this.ownUiSuppressionController = ownUiSuppressionController;
        this.captureUiState = captureUiState;
        this.ShowCloseButton = false;
        this.RespectCloseHotkey = false;
        this.AllowClickthrough = false;
        this.DisableFadeInFadeOut = true;
        this.DisableWindowSounds = true;
    }

    public bool IsSuppressed => this.ownUiSuppressionController.IsSuppressed;

    public void Dispose()
    {
        this.captureUiState.IsShortcutRecording = false;
    }

    public override void OnClose()
    {
        this.captureUiState.IsShortcutRecording = false;
    }

    public void OpenRecording()
    {
        this.captureState = new ShortcutCaptureState();
        this.previousPressedKeys.Clear();
        this.error = null;
        this.captureUiState.IsShortcutRecording = true;
        this.IsOpen = true;
    }

    public override bool DrawConditions()
    {
        return !this.ownUiSuppressionController.IsSuppressed;
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(viewport.Size, ImGuiCond.Always);
    }

    public override void Draw()
    {
        this.captureUiState.IsShortcutRecording = true;
        ImGui.SetNextFrameWantCaptureKeyboard(true);

        var uiScale = BazookaLensTheme.UiScale;
        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetWindowDrawList();
        var viewportPos = viewport.Pos;
        var viewportSize = viewport.Size;
        var viewportMax = viewportPos + viewportSize;
        drawList.AddRectFilled(viewportPos, viewportMax, ImGui.GetColorU32(BazookaLensTheme.BackdropVeil));

        var scaledPanelSize = BazookaLensTheme.Scaled(LogicalPanelSize, uiScale);
        var panelSize = new Vector2(
            MathF.Min(scaledPanelSize.X, MathF.Max(160f, viewportSize.X - BazookaLensTheme.Scaled(32f, uiScale))),
            MathF.Min(scaledPanelSize.Y, MathF.Max(120f, viewportSize.Y - BazookaLensTheme.Scaled(32f, uiScale))));
        var panelPadding = BazookaLensTheme.Scaled(LogicalPanelPadding, uiScale);
        var panelRounding = BazookaLensTheme.Scaled(BazookaLensTheme.PillRounding, uiScale);

        var panelPos = viewportPos + ((viewportSize - panelSize) * 0.5f);
        drawList.AddRectFilled(panelPos, panelPos + panelSize, ImGui.GetColorU32(BazookaLensTheme.PanelFill), panelRounding);
        drawList.AddRect(panelPos, panelPos + panelSize, ImGui.GetColorU32(BazookaLensTheme.PillBorder), panelRounding, ImDrawFlags.None, MathF.Max(1f, uiScale));

        ImGui.SetCursorScreenPos(viewportPos);
        ImGui.InvisibleButton("##BazookaLensShortcutOverlayBackdrop", viewportSize);
        ImGui.SetItemAllowOverlap();

        ImGui.SetCursorScreenPos(panelPos + panelPadding);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(panelPos.X + panelSize.X - panelPadding.X);
        ImGui.TextUnformatted(Loc.T("shortcut_overlay.title"));
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("shortcut_overlay.hint_keys"));
        ImGui.TextColored(BazookaLensTheme.MutedText, Loc.T("shortcut_overlay.hint_actions"));
        ImGui.Spacing();
        ImGui.TextUnformatted(Loc.Tf("shortcut_overlay.saved", KeyboardShortcut.Format(this.configuration.Shortcut)));
        ImGui.TextUnformatted(Loc.Tf("shortcut_overlay.listening", this.FormatListeningText()));
        if (this.error is not null)
            ImGui.TextColored(BazookaLensTheme.ErrorText, this.error);

        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button($"{Loc.T("common.cancel")}##ShortcutCapture"))
            this.CloseRecording(clearShortcut: false);
        ImGui.EndGroup();

        if (this.IsOpen)
            this.ScanPressedKeys();
    }

    private void ScanPressedKeys()
    {
        var currentPressedKeys = PluginServices.KeyState.GetValidVirtualKeys()
            .Where(key => PluginServices.KeyState[key])
            .ToHashSet();

        this.captureState.SyncHeldModifiers(currentPressedKeys);
        this.error = this.captureState.Error;

        var newlyPressedKeys = ShortcutCaptureState.OrderNewKeysForRecording(currentPressedKeys, this.previousPressedKeys);

        foreach (var key in newlyPressedKeys)
        {
            var result = this.captureState.RecordKey(key);
            if (result.IsComplete)
            {
                this.configuration.Shortcut = result.Shortcut;
                this.configuration.Save();
                this.CloseRecording(clearShortcut: false);
                break;
            }

            if (result.IsCleared)
            {
                this.configuration.Shortcut = null;
                this.configuration.Save();
                this.CloseRecording(clearShortcut: true);
                break;
            }

            if (result.IsCanceled)
            {
                this.CloseRecording(clearShortcut: false);
                break;
            }

            this.error = result.Error;
        }

        this.previousPressedKeys.Clear();
        foreach (var key in currentPressedKeys)
            this.previousPressedKeys.Add(key);
    }

    private void CloseRecording(bool clearShortcut)
    {
        if (clearShortcut)
            this.configuration.Shortcut = null;

        this.captureUiState.IsShortcutRecording = false;
        this.IsOpen = false;
    }

    private string FormatListeningText()
    {
        if (this.captureState.PendingKeys.Count == 0)
            return Loc.T("shortcut_overlay.waiting");

        var pending = string.Join("+", this.captureState.PendingKeys.Select(KeyboardShortcut.FormatKey));
        return $"{pending} + ...";
    }
}
