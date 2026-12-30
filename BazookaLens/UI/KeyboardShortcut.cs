using System;
using BazookaLens.Localization;
using Dalamud.Game.ClientState.Keys;

namespace BazookaLens.UI;

[Serializable]
internal sealed record KeyboardShortcut(IReadOnlyList<VirtualKey> Keys)
{
    public VirtualKey MainKey => this.Keys.Count == 0 ? VirtualKey.NO_KEY : this.Keys[^1];

    public IReadOnlyList<VirtualKey> Modifiers => this.Keys.Count <= 1
        ? []
        : this.Keys.Take(this.Keys.Count - 1).ToArray();

    public static string Format(KeyboardShortcut? shortcut)
    {
        return shortcut?.ToString() ?? Loc.T("shortcut.not_set");
    }

    public override string ToString()
    {
        return string.Join("+", this.Keys.Select(FormatKey));
    }

    internal static string FormatKey(VirtualKey key)
    {
        return (int)key switch
        {
            0x11 => "Ctrl",
            0x10 => "Shift",
            0x12 => "Alt",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x20 => "Space",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x23 => "End",
            0x24 => "Home",
            0x2C => "PrtScr",
            0x2D => "Ins",
            0x91 => "ScrollLock",
            >= 0x60 and <= 0x69 => $"Num{(int)key - 0x60}",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            >= 0x70 and <= 0x87 => $"F{(int)key - 0x6F}",
            >= 0x30 and <= 0x39 => ((char)(int)key).ToString(),
            >= 0x41 and <= 0x5A => ((char)(int)key).ToString(),
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => key.ToString(),
        };
    }
}
