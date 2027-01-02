using Godot;

/// <summary>
/// The one shared Game2D button theme. Every Game2D button factory applies
/// these states so hover, pressed, focus, and disabled read the same
/// everywhere: normal iron, a lighter iron on hover, a darker iron while
/// pressed, and a dimmed iron with a muted border when disabled. The
/// colours reuse the existing Game2D palette; no separate theme resource
/// is involved.
/// </summary>
public static class VesperButtonStyles
{
    static readonly Color Panel = new("241e18");
    static readonly Color Hover = new("2e261c");
    static readonly Color Pressed = new("1c160e");
    static readonly Color Disabled = new("171310");
    static readonly Color DisabledBorder = new("6a6054");
    static readonly Color Gold = new("d4a017");
    static readonly Color Parchment = new("e8dcc8");
    static readonly Color Muted = new("a89880");

    public static StyleBoxFlat MakeStyle(Color background, Color border, int marginHorizontal, int marginVertical) =>
        new()
        {
            BgColor = background,
            BorderColor = border,
            BorderWidthBottom = 1,
            BorderWidthTop = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            ContentMarginLeft = marginHorizontal,
            ContentMarginRight = marginHorizontal,
            ContentMarginTop = marginVertical,
            ContentMarginBottom = marginVertical,
        };

    public static void Apply(Button button, int marginHorizontal = 10, int marginVertical = 6, int? fontSize = null)
    {
        button.AddThemeColorOverride("font_color", Parchment);
        button.AddThemeColorOverride("font_hover_color", Gold);
        button.AddThemeColorOverride("font_pressed_color", Gold);
        button.AddThemeColorOverride("font_focus_color", Gold);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        if (fontSize is { } size)
            button.AddThemeFontSizeOverride("font_size", size);

        button.AddThemeStyleboxOverride("normal", MakeStyle(Panel, Gold, marginHorizontal, marginVertical));
        button.AddThemeStyleboxOverride("hover", MakeStyle(Hover, Gold, marginHorizontal, marginVertical));
        button.AddThemeStyleboxOverride("pressed", MakeStyle(Pressed, Gold, marginHorizontal, marginVertical));
        // Keyboard focus differs from hover: a thicker, brighter border
        // on the panel background so focus is visible even when the
        // pointer is also over the button.
        var focus = MakeStyle(Panel, new Color("ffe98a"), marginHorizontal, marginVertical);
        focus.DrawCenter = false;
        focus.BorderWidthBottom = 2;
        focus.BorderWidthTop = 2;
        focus.BorderWidthLeft = 2;
        focus.BorderWidthRight = 2;
        button.AddThemeStyleboxOverride("focus", focus);
        button.AddThemeStyleboxOverride("disabled", MakeStyle(Disabled, DisabledBorder, marginHorizontal, marginVertical));
    }
}
