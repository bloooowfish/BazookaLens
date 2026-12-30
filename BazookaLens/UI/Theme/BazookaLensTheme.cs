using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace BazookaLens.UI.Theme;

internal readonly struct SurfaceCardScope
{
    public SurfaceCardScope(
        ImDrawListPtr drawList,
        Vector2 outerMin,
        float outerWidth,
        float innerWidth,
        Vector2 padding,
        Vector4 fillColor,
        Vector4 borderColor,
        float rounding,
        float borderThickness)
    {
        this.DrawList = drawList;
        this.OuterMin = outerMin;
        this.OuterWidth = outerWidth;
        this.InnerWidth = innerWidth;
        this.Padding = padding;
        this.FillColor = fillColor;
        this.BorderColor = borderColor;
        this.Rounding = rounding;
        this.BorderThickness = borderThickness;
    }

    public ImDrawListPtr DrawList { get; }

    public Vector2 OuterMin { get; }

    public float OuterWidth { get; }

    public float InnerWidth { get; }

    public float InnerRight => this.OuterMin.X + this.Padding.X + this.InnerWidth;

    public Vector2 Padding { get; }

    public Vector4 FillColor { get; }

    public Vector4 BorderColor { get; }

    public float Rounding { get; }

    public float BorderThickness { get; }
}

internal static class BazookaLensTheme
{
    public const float PillRounding = 6f;
    public const float HudPillRounding = 8f;
    public const float CardRounding = 5f;
    public const float ButtonRounding = 4f;
    public const float FooterHeight = 60f;

    private const int WindowChromeVarCount = 10;
    private const int WindowChromeColorCount = 24;

    // Concept C (Ultra-Compact Pro): Neutral Obsidian & Electric Teal with clear frame contrast.
    public static readonly Vector4 AccentPrimary = new(0.110f, 0.620f, 0.639f, 1f);      // #1C9EA3
    public static readonly Vector4 AccentHovered = new(0.145f, 0.722f, 0.745f, 1f);      // #25B8BE
    public static readonly Vector4 AccentActive = new(0.082f, 0.502f, 0.522f, 1f);       // #158085

    // Danger colors for Cancel / Delete actions.
    public static readonly Vector4 DangerPrimary = new(0.659f, 0.231f, 0.231f, 1f);      // #A83B3B
    public static readonly Vector4 DangerHovered = new(0.761f, 0.290f, 0.290f, 1f);
    public static readonly Vector4 DangerActive = new(0.549f, 0.173f, 0.173f, 1f);

    // Semantic text colors.
    public static readonly Vector4 SuccessText = new(0.298f, 0.851f, 0.545f, 1f);        // #4CD98B
    public static readonly Vector4 WarningText = new(0.949f, 0.722f, 0.294f, 1f);        // #F2B84B
    public static readonly Vector4 ErrorText = new(0.949f, 0.361f, 0.361f, 1f);          // #F25C5C
    public static readonly Vector4 InfoText = new(0.447f, 0.839f, 0.902f, 1f);           // #72D6E6
    public static readonly Vector4 PrimaryText = new(0.949f, 0.965f, 0.980f, 1f);        // #F2F6FA
    public static readonly Vector4 MutedText = new(0.580f, 0.624f, 0.690f, 0.96f);       // #949FB0
    public static readonly Vector4 SectionTitleText = new(0.494f, 0.839f, 0.851f, 1f);   // #7ED6D9

    // Window & surface chrome.
    public static readonly Vector4 WindowBg = new(0.059f, 0.071f, 0.090f, 0.96f);        // #0F1217
    public static readonly Vector4 TitleBg = new(0.043f, 0.051f, 0.067f, 0.98f);         // #0B0D11
    public static readonly Vector4 TitleBgActive = new(0.055f, 0.067f, 0.090f, 0.98f);   // #0E1117
    public static readonly Vector4 WindowBorder = new(1f, 1f, 1f, 0.17f);
    public static readonly Vector4 SeparatorColor = new(1f, 1f, 1f, 0.10f);

    // Interactive neutral control fills (lifted above card surface for clear separation).
    public static readonly Vector4 ControlFill = new(0.133f, 0.157f, 0.204f, 0.98f);     // #222834
    public static readonly Vector4 ControlHovered = new(0.173f, 0.204f, 0.267f, 1f);     // #2C3444
    public static readonly Vector4 ControlActive = new(0.098f, 0.451f, 0.471f, 1f);
    public static readonly Vector4 InputFill = new(0.106f, 0.125f, 0.165f, 0.98f);       // #1B202A
    public static readonly Vector4 InputHovered = new(0.137f, 0.161f, 0.216f, 1f);       // #232937
    public static readonly Vector4 InputActive = new(0.157f, 0.192f, 0.255f, 1f);        // #283141

    // Overlay surfaces and pills.
    public static readonly Vector4 PillFill = new(13f / 255f, 15f / 255f, 19f / 255f, 0.94f);
    public static readonly Vector4 PillBorder = new(1f, 1f, 1f, 0.18f);
    public static readonly Vector4 BackdropVeil = new(0f, 0f, 0f, 0.62f);

    // Floating toolbar controls.
    public static readonly Vector4 ToolbarButtonFill = ControlFill;
    public static readonly Vector4 ToolbarButtonHovered = ControlHovered;
    public static readonly Vector4 ToolbarButtonActive = ControlActive;
    public static readonly Vector4 ToolbarActivePresetFill = new(0.095f, 0.380f, 0.396f, 0.96f);

    // Crop frame, handles, snap guide, and dual-stroke guide shadow.
    public static readonly Vector4 FrameBorder = new(0.145f, 0.780f, 0.808f, 1f);
    public static readonly Vector4 FrameBorderPreview = new(0.145f, 0.780f, 0.808f, 0.85f);
    public static readonly Vector4 AnchorCue = new(0.145f, 0.780f, 0.808f, 0.12f);
    public static readonly Vector4 AnchorCueHovered = new(0.145f, 0.780f, 0.808f, 0.28f);
    public static readonly Vector4 AnchorCueBorder = new(0.145f, 0.780f, 0.808f, 0.50f);
    public static readonly Vector4 EdgeTick = new(0.145f, 0.780f, 0.808f, 0.84f);
    public static readonly Vector4 EdgeTickActive = new(0.85f, 0.99f, 1f, 1f);
    public static readonly Vector4 SnapGuideLine = new(1f, 0.45f, 0.92f, 0.90f);
    public static readonly Vector4 GuideShadow = new(0f, 0f, 0f, 0.62f);

    // Progress HUD, cards, and panels.
    public static readonly Vector4 ProgressBorder = new(0.145f, 0.780f, 0.808f, 0.76f);
    public static readonly Vector4 ProgressTrack = new(1f, 1f, 1f, 0.14f);
    public static readonly Vector4 ProgressFill = new(0.145f, 0.780f, 0.808f, 0.92f);
    public static readonly Vector4 PanelFill = new(0.055f, 0.063f, 0.078f, 0.97f);
    public static readonly Vector4 SurfaceCardFill = new(0.086f, 0.102f, 0.133f, 0.96f);    // #161A22
    public static readonly Vector4 SurfaceCardAltFill = new(0.071f, 0.082f, 0.106f, 0.96f); // #12151B
    public static readonly Vector4 SurfaceCardBorder = new(1f, 1f, 1f, 0.12f);

    // ONLY access during ImGui Draw; NEVER call from constructors or unit tests.
    public static float UiScale => MathF.Max(0.5f, ImGuiHelpers.GlobalScale);

    public static float Scaled(float logical, float scale) => logical * MathF.Max(0.5f, scale);

    public static Vector2 Scaled(Vector2 logical, float scale) => logical * MathF.Max(0.5f, scale);

    public static void PushWindowChrome(float uiScale)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, Scaled(CardRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, Scaled(CardRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, Scaled(ButtonRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, MathF.Max(1f, uiScale * 0.75f));
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, Scaled(ButtonRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, Scaled(ButtonRounding, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, Scaled(5f, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, Scaled(6f, uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Scaled(new Vector2(7f, 4f), uiScale));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Scaled(new Vector2(6f, 6f), uiScale));

        ImGui.PushStyleColor(ImGuiCol.WindowBg, WindowBg);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, TitleBg);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, TitleBgActive);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, WindowBg);
        ImGui.PushStyleColor(ImGuiCol.Border, WindowBorder);
        ImGui.PushStyleColor(ImGuiCol.Separator, SeparatorColor);
        ImGui.PushStyleColor(ImGuiCol.Button, ControlFill);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ControlHovered);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ControlActive);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, InputFill);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, InputHovered);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, InputActive);
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.110f, 0.620f, 0.639f, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.145f, 0.722f, 0.745f, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, AccentPrimary);
        ImGui.PushStyleColor(ImGuiCol.Tab, SurfaceCardAltFill);
        ImGui.PushStyleColor(ImGuiCol.TabHovered, ControlHovered);
        ImGui.PushStyleColor(ImGuiCol.TabActive, AccentPrimary);
        ImGui.PushStyleColor(ImGuiCol.TabUnfocused, SurfaceCardAltFill);
        ImGui.PushStyleColor(ImGuiCol.TabUnfocusedActive, ControlFill);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, AccentHovered);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, AccentPrimary);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, AccentHovered);
        ImGui.PushStyleColor(ImGuiCol.Text, PrimaryText);
    }

    public static void PopWindowChrome()
    {
        ImGui.PopStyleColor(WindowChromeColorCount);
        ImGui.PopStyleVar(WindowChromeVarCount);
    }

    public static float MeasureIconTextButtonWidth(
        FontAwesomeIcon icon,
        string text,
        float uiScale,
        float padXLogical = 10f,
        float gapLogical = 6f)
    {
        var iconString = icon.ToIconString();
        Vector2 iconSize;
        ImGui.PushFont(UiBuilder.IconFont);
        try
        {
            iconSize = ImGui.CalcTextSize(iconString);
        }
        finally
        {
            ImGui.PopFont();
        }

        var textSize = string.IsNullOrEmpty(text) ? Vector2.Zero : ImGui.CalcTextSize(text);
        var gap = string.IsNullOrEmpty(text) ? 0f : Scaled(gapLogical, uiScale);
        var padX = Scaled(padXLogical, uiScale);
        return MathF.Ceiling((padX * 2f) + iconSize.X + gap + textSize.X);
    }

    public static bool DrawIconTextButton(
        string id,
        FontAwesomeIcon icon,
        string text,
        float uiScale,
        Vector4? fill = null,
        Vector4? hovered = null,
        Vector4? active = null,
        Vector2? size = null,
        float padXLogical = 10f,
        float gapLogical = 6f)
    {
        var iconString = icon.ToIconString();
        var iconFont = UiBuilder.IconFont;
        var textFont = ImGui.GetFont();
        var textFontSize = ImGui.GetFontSize();

        Vector2 iconSize;
        float iconFontSize;
        ImGui.PushFont(iconFont);
        try
        {
            iconSize = ImGui.CalcTextSize(iconString);
            iconFontSize = ImGui.GetFontSize();
        }
        finally
        {
            ImGui.PopFont();
        }

        var textSize = string.IsNullOrEmpty(text) ? Vector2.Zero : ImGui.CalcTextSize(text);
        var gap = string.IsNullOrEmpty(text) ? 0f : Scaled(gapLogical, uiScale);
        var padX = Scaled(padXLogical, uiScale);

        var requestedSize = size ?? Vector2.Zero;
        var buttonWidth = requestedSize.X > 0f
            ? requestedSize.X
            : MathF.Ceiling((padX * 2f) + iconSize.X + gap + textSize.X);
        var buttonHeight = requestedSize.Y > 0f ? requestedSize.Y : ImGui.GetFrameHeight();

        var pushedColors = 0;
        if (fill.HasValue)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, fill.Value);
            pushedColors++;
        }

        if (hovered.HasValue)
        {
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, hovered.Value);
            pushedColors++;
        }

        if (active.HasValue)
        {
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, active.Value);
            pushedColors++;
        }

        var clicked = ImGui.Button($"##{id}", new Vector2(buttonWidth, buttonHeight));

        if (pushedColors > 0)
            ImGui.PopStyleColor(pushedColors);

        var rectMin = ImGui.GetItemRectMin();
        var rectMax = ImGui.GetItemRectMax();
        var rectSize = rectMax - rectMin;
        var contentWidth = iconSize.X + gap + textSize.X;
        var startX = MathF.Round(rectMin.X + ((rectSize.X - contentWidth) * 0.5f));
        var fgColor = ImGui.GetColorU32(ImGuiCol.Text);
        var drawList = ImGui.GetWindowDrawList();

        var iconPos = new Vector2(startX, MathF.Round(rectMin.Y + ((rectSize.Y - iconSize.Y) * 0.5f)));
        drawList.AddText(iconFont, iconFontSize, iconPos, fgColor, iconString);

        if (!string.IsNullOrEmpty(text))
        {
            var textPos = new Vector2(
                startX + iconSize.X + gap,
                MathF.Round(rectMin.Y + ((rectSize.Y - textSize.Y) * 0.5f)));
            drawList.AddText(textFont, textFontSize, textPos, fgColor, text);
        }

        return clicked;
    }

    public static bool DrawIconButton(
        string id,
        FontAwesomeIcon icon,
        Vector2 size,
        bool isActive = false,
        bool transparent = false)
    {
        var pushedColors = 0;
        var pushedBorder = false;

        if (transparent)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ControlHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, ControlActive);
            pushedColors = 3;
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
            pushedBorder = true;
        }
        else if (isActive)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, AccentPrimary);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentHovered);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentActive);
            pushedColors = 3;
        }

        var clicked = ImGui.Button($"##{id}", size);

        if (pushedBorder)
            ImGui.PopStyleVar();
        if (pushedColors > 0)
            ImGui.PopStyleColor(pushedColors);

        var iconString = icon.ToIconString();
        var iconFont = UiBuilder.IconFont;
        Vector2 iconSize;
        float iconFontSize;
        ImGui.PushFont(iconFont);
        try
        {
            iconSize = ImGui.CalcTextSize(iconString);
            iconFontSize = ImGui.GetFontSize();
        }
        finally
        {
            ImGui.PopFont();
        }

        var rectMin = ImGui.GetItemRectMin();
        var rectMax = ImGui.GetItemRectMax();
        var rectSize = rectMax - rectMin;
        var iconPos = new Vector2(
            MathF.Round(rectMin.X + ((rectSize.X - iconSize.X) * 0.5f)),
            MathF.Round(rectMin.Y + ((rectSize.Y - iconSize.Y) * 0.5f)));
        ImGui.GetWindowDrawList().AddText(iconFont, iconFontSize, iconPos, ImGui.GetColorU32(ImGuiCol.Text), iconString);

        return clicked;
    }

    public static void DrawVerticalDivider(float uiScale, float? heightOverride = null)
    {
        var frameHeight = ImGui.GetFrameHeight();
        var dividerHeight = MathF.Min(frameHeight, heightOverride ?? Scaled(16f, uiScale));
        var width = Scaled(5f, uiScale);
        var start = ImGui.GetCursorScreenPos();
        var x = MathF.Round(start.X + (width * 0.5f));
        var yTop = start.Y + ((frameHeight - dividerHeight) * 0.5f);
        ImGui.GetWindowDrawList().AddLine(
            new Vector2(x, yTop),
            new Vector2(x, yTop + dividerHeight),
            ImGui.GetColorU32(PillBorder),
            MathF.Max(1f, uiScale * 0.75f));
        ImGui.Dummy(new Vector2(width, frameHeight));
    }

    public static SurfaceCardScope BeginSurfaceCard(
        float uiScale,
        Vector2? paddingLogical = null,
        Vector4? fillColor = null,
        Vector4? borderColor = null)
    {
        var padding = Scaled(paddingLogical ?? new Vector2(8f, 7f), uiScale);
        var outerMin = ImGui.GetCursorScreenPos();
        var outerWidth = MathF.Max(40f, ImGui.GetContentRegionAvail().X);
        var innerWidth = MathF.Max(20f, outerWidth - (padding.X * 2f));
        var drawList = ImGui.GetWindowDrawList();

        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);

        ImGui.SetCursorScreenPos(outerMin + padding);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(outerMin.X + outerWidth - padding.X);

        return new SurfaceCardScope(
            drawList,
            outerMin,
            outerWidth,
            innerWidth,
            padding,
            fillColor ?? SurfaceCardFill,
            borderColor ?? SurfaceCardBorder,
            Scaled(CardRounding, uiScale),
            MathF.Max(1f, uiScale * 0.75f));
    }

    public static void EndSurfaceCard(in SurfaceCardScope scope)
    {
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        var groupMax = ImGui.GetItemRectMax();
        var outerMax = new Vector2(
            scope.OuterMin.X + scope.OuterWidth,
            MathF.Max(scope.OuterMin.Y + (scope.Padding.Y * 2f), groupMax.Y + scope.Padding.Y));

        scope.DrawList.ChannelsSetCurrent(0);
        scope.DrawList.AddRectFilled(scope.OuterMin, outerMax, ImGui.GetColorU32(scope.FillColor), scope.Rounding);
        scope.DrawList.AddRect(
            scope.OuterMin,
            outerMax,
            ImGui.GetColorU32(scope.BorderColor),
            scope.Rounding,
            ImDrawFlags.None,
            scope.BorderThickness);
        scope.DrawList.ChannelsMerge();

        ImGui.SetCursorScreenPos(new Vector2(scope.OuterMin.X, outerMax.Y));
        ImGui.Dummy(Vector2.Zero);
    }

    public static Vector4 ColorFromRgba(uint rgba, float alphaMultiplier = 1f)
    {
        var r = ((rgba >> 24) & 0xFFu) / 255f;
        var g = ((rgba >> 16) & 0xFFu) / 255f;
        var b = ((rgba >> 8) & 0xFFu) / 255f;
        var a = (rgba & 0xFFu) / 255f;
        var alpha = Math.Clamp(a * Math.Clamp(alphaMultiplier, 0f, 1f), 0f, 1f);
        return new Vector4(r, g, b, alpha);
    }

    public static uint RgbaFromColor(Vector4 color)
    {
        var r = (uint)Math.Clamp((int)MathF.Round(color.X * 255f), 0, 255);
        var g = (uint)Math.Clamp((int)MathF.Round(color.Y * 255f), 0, 255);
        var b = (uint)Math.Clamp((int)MathF.Round(color.Z * 255f), 0, 255);
        var a = (uint)Math.Clamp((int)MathF.Round(color.W * 255f), 0, 255);
        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    public static Vector4 ScaleAlpha(Vector4 color, float alphaMultiplier)
    {
        return color with { W = Math.Clamp(color.W * Math.Clamp(alphaMultiplier, 0f, 1f), 0f, 1f) };
    }
}
