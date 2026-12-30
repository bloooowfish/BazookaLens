using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;

namespace BazookaLens.UI;

internal enum HotkeyAction
{
    None,
    StartCapture,
    CancelCapture,
}

internal sealed class HotkeyService
{
    private readonly IKeyState keyState;
    private readonly Func<KeyboardShortcut?> shortcutProvider;
    private readonly Func<bool> canTrigger;
    private readonly Func<Task> triggerAsync;
    private readonly Func<bool>? isCapturingProvider;
    private readonly Func<bool>? onCancelCapture;
    private KeyboardShortcut? previousShortcut;
    private bool wasPressed;

    public HotkeyService(
        IKeyState keyState,
        Func<KeyboardShortcut?> shortcutProvider,
        Func<bool> canTrigger,
        Func<Task> triggerAsync)
        : this(keyState, shortcutProvider, canTrigger, triggerAsync, isCapturingProvider: null, onCancelCapture: null)
    {
    }

    public HotkeyService(
        IKeyState keyState,
        Func<KeyboardShortcut?> shortcutProvider,
        Func<bool> canTrigger,
        Func<Task> triggerAsync,
        Func<bool>? isCapturingProvider,
        Func<bool>? onCancelCapture)
    {
        this.keyState = keyState;
        this.shortcutProvider = shortcutProvider;
        this.canTrigger = canTrigger;
        this.triggerAsync = triggerAsync;
        this.isCapturingProvider = isCapturingProvider;
        this.onCancelCapture = onCancelCapture;
    }

    public static bool IsPressed(KeyboardShortcut? shortcut, IReadOnlyCollection<VirtualKey> pressedKeys)
    {
        if (shortcut is null || shortcut.Keys.Count == 0)
            return false;

        var requiredModifiers = new HashSet<VirtualKey>();
        VirtualKey? triggerKey = null;
        foreach (var rawKey in shortcut.Keys)
        {
            var normalizedKey = KeyboardShortcutValidator.NormalizeKey(rawKey);
            if (KeyboardShortcutValidator.IsModifier(normalizedKey))
            {
                requiredModifiers.Add(normalizedKey);
            }
            else
            {
                if (triggerKey.HasValue)
                    return false;

                triggerKey = normalizedKey;
            }
        }

        if (!triggerKey.HasValue)
            return false;

        var pressedModifiers = new HashSet<VirtualKey>();
        var pressedNonModifiers = new HashSet<VirtualKey>();
        foreach (var key in pressedKeys)
        {
            if (!KeyboardShortcutValidator.IsKeyboardKey(key))
                continue;

            var normalizedKey = KeyboardShortcutValidator.NormalizeKey(key);
            if (KeyboardShortcutValidator.IsModifier(normalizedKey))
                pressedModifiers.Add(normalizedKey);
            else
                pressedNonModifiers.Add(normalizedKey);
        }

        return pressedModifiers.SetEquals(requiredModifiers)
            && pressedNonModifiers.Contains(triggerKey.Value);
    }

    public static bool ShouldTrigger(
        KeyboardShortcut? currentShortcut,
        KeyboardShortcut? previousShortcut,
        bool pressed,
        bool wasPressed,
        bool canTrigger)
    {
        return currentShortcut is not null
            && SameShortcut(currentShortcut, previousShortcut)
            && pressed
            && !wasPressed
            && canTrigger;
    }

    public static HotkeyAction DecideAction(
        KeyboardShortcut? currentShortcut,
        KeyboardShortcut? previousShortcut,
        bool pressed,
        bool wasPressed,
        bool isCapturing,
        bool canTrigger)
    {
        if (currentShortcut is null
            || !SameShortcut(currentShortcut, previousShortcut)
            || !pressed
            || wasPressed)
        {
            return HotkeyAction.None;
        }

        if (isCapturing)
            return HotkeyAction.CancelCapture;

        return canTrigger ? HotkeyAction.StartCapture : HotkeyAction.None;
    }

    public void OnFrameworkUpdate(IFramework framework)
    {
        var shortcut = this.shortcutProvider();
        var pressed = shortcut is not null && this.IsPressed(shortcut);
        var isCapturing = this.isCapturingProvider?.Invoke() == true;
        var action = DecideAction(
            shortcut,
            this.previousShortcut,
            pressed,
            this.wasPressed,
            isCapturing,
            canTrigger: !isCapturing && this.canTrigger());

        switch (action)
        {
            case HotkeyAction.CancelCapture:
                _ = this.onCancelCapture?.Invoke();
                break;
            case HotkeyAction.StartCapture:
                _ = this.triggerAsync();
                break;
        }

        this.wasPressed = pressed;
        this.previousShortcut = shortcut;
    }

    private bool IsPressed(KeyboardShortcut shortcut)
    {
        if (!KeyboardShortcutValidator.TryCreate(shortcut.Keys, out _, out _))
            return false;

        var pressedKeys = this.keyState.GetValidVirtualKeys()
            .Where(key => this.keyState[key])
            .ToArray();
        return IsPressed(shortcut, pressedKeys);
    }

    private static bool SameShortcut(KeyboardShortcut? left, KeyboardShortcut? right)
    {
        if (left is null || right is null)
            return left is null && right is null;

        return left.Keys.SequenceEqual(right.Keys);
    }
}
