using GlazeShell.Core.Theming;

namespace GlazeShell.Core.Tests.Theming;

[TestClass]
public sealed class DesktopLabelContrastTests
{
    [TestMethod]
    public void WhiteLabelsUseMinimumShadeAcrossGrayRamp()
    {
        for (int i = 0; i <= 255; i++)
        {
            var value = (byte)i;
            var color = new GlazeColor(value, value, value);
            var shade = DesktopLabelContrast.Shade(color);
            double Ratio(int alpha) => GlazeColor.White.ContrastRatio(GlazeColor.Mix(color, GlazeColor.Black, alpha / 255.0));
            Assert.IsGreaterThanOrEqualTo(4.5, Ratio(shade));
            if (shade > 0) Assert.IsLessThan(4.5, Ratio(shade - 1));
        }
    }

    [TestMethod]
    public void BrightStripeProtectsEntireLabel()
    {
        byte[] pixels = [0, 0, 0, 255, 255, 255, 255, 255, 30, 30, 30, 255];
        Assert.AreEqual(DesktopLabelContrast.Shade(GlazeColor.White), DesktopLabelContrast.ShadeSamples(pixels));
        Assert.AreEqual((byte)0, DesktopLabelContrast.Shade(GlazeColor.Black));
    }
}
