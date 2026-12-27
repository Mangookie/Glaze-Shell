namespace GlazeShell.Core.Theming;

public static class TopBarMaterial
{
    public static GlazeTheme PanelTheme(GlazeTheme theme, GlassBackdrop? sample)
    {
        if (sample is not { } behind) return theme;
        var pearl = theme.IsLight ? new GlazeColor(218, 228, 242) : new GlazeColor(41, 51, 68);
        var tint = GlazeColor.Mix(theme.Glass, pearl, 0.26);
        return theme with { Glass = GlazeColor.Mix(tint, behind.Average, 0.035).WithAlpha(255) };
    }

    public static GlazeColor Backing(GlazeTheme theme, int transparency, bool matte, bool hasGlass) =>
        theme.Glass.WithAlpha(hasGlass ? GlazePalette.PanelGlassAlphaFor(transparency, matte) : byte.MaxValue);

    public static GlazeColor Pill(GlazeTheme theme) =>
        GlazeColor.Mix(GlazePalette.InsetSurface(theme), GlazeColor.White, theme.IsLight ? 0.62 : 0.07);
}
