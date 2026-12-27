namespace GlazeShell.Core.Theming;

public static class DesktopLabelContrast
{
    private const double Minimum = 4.5;

    public static byte Shade(GlazeColor background)
    {
        if (GlazeColor.White.ContrastRatio(background) >= Minimum) return 0;
        int low = 0, high = 255;
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            var surface = GlazeColor.Mix(background, GlazeColor.Black, middle / 255.0);
            if (GlazeColor.White.ContrastRatio(surface) >= Minimum) high = middle;
            else low = middle;
        }
        return (byte)high;
    }

    public static byte ShadeSamples(ReadOnlySpan<byte> pixels)
    {
        if (pixels.IsEmpty || pixels.Length % 4 != 0)
            throw new ArgumentException("Expected complete BGRA samples.", nameof(pixels));

        byte shade = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var color = new GlazeColor(pixels[i + 2], pixels[i + 1], pixels[i]);
            var surface = GlazeColor.Mix(color, GlazeColor.Black, shade / 255.0);
            if (GlazeColor.White.ContrastRatio(surface) < Minimum) shade = Shade(color);
        }
        return shade;
    }
}
