using System.Numerics;
using BazookaLens.UI;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Windowing;

namespace BazookaLens.Windows;

internal sealed class ShortcutCaptureOverlayWindow : Window, IDisposable
{
    private static readonly Vector2 PanelSize = new(420, 215);
    private static readonly Vector2 PanelPadding = new(18, 16);
    private static readonly Vector4 BackdropColor = new(0f, 0f, 0f, 0.62f);
    private static readonly Vector4 PanelFillColor = new(0.08f, 0.09f, 0.11f, 0.96f);
    private static readonly Vector4 PanelBorderColor = new(1f, 1f, 1f, 0.18f);
    private static readonly Vector4 MutedTextColor = new(0.72f, 0.75f, 0.80f, 1f);
    private static readonly Vector4 ErrorTextColor = new(1f, 0.35f, 0.35f, 1f);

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

        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetWindowDrawList();
        var viewportPos = viewport.Pos;
        var viewportSize = viewport.Size;
        var viewportMax = viewportPos + viewportSize;
        drawList.AddRectFilled(viewportPos, viewportMax, ImGui.GetColorU32(BackdropColor));

        var panelPos = viewportPos + (viewportSize - PanelSize) / 2f;
        drawList.AddRectFilled(panelPos, panelPos + PanelSize, ImGui.GetColorU32(PanelFillColor), 6f);
        drawList.AddRect(panelPos, panelPos + PanelSize, ImGui.GetColorU32(PanelBorderColor), 6f);

        ImGui.SetCursorScreenPos(viewportPos);
        ImGui.InvisibleButton("##BazookaLensShortcutOverlayBackdrop", viewportSize);
        ImGui.SetItemAllowOverlap();

        ImGui.SetCursorScreenPos(panelPos + PanelPadding);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(panelPos.X + PanelSize.X - PanelPadding.X);
        ImGui.TextUnformatted("Press a new shortcut");
        ImGui.TextColored(MutedTextColor, "Ctrl / Shift / Alt + key (max 2 modifiers), or F1-F24 alone.");
        ImGui.TextColored(MutedTextColor, "Esc cancels · Backspace / Delete clears.");
        ImGui.Spacing();
        ImGui.TextUnformatted($"Saved: {KeyboardShortcut.Format(this.configuration.Shortcut)}");
        ImGui.TextUnformatted($"Listening: {this.FormatListeningText()}");
        if (this.error is not null)
            ImGui.TextColored(ErrorTextColor, this.error);

        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button("Cancel##ShortcutCapture"))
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
            return "Waiting for key...";

        var pending = string.Join("+", this.captureState.PendingKeys.Select(KeyboardShortcut.FormatKey));
        return $"{pending} + ...";
    }
}
