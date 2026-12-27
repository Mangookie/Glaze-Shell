using GlazeShell.Core.Theming;

namespace GlazeShell.Core.Tests.Theming;

[TestClass]
public sealed class TopBarMaterialTests
{
    [TestMethod]
    public void MatteHasObservableHeadroomEvenOverMixedBackgrounds()
    {
        foreach (var light in new[] { true, false })
        {
            var theme = GlazePalette.Create(light, null, null);
            var clear = TopBarMaterial.Backing(theme, 90, matte: false, hasGlass: true);
            var matte = TopBarMaterial.Backing(theme, 90, matte: true, hasGlass: true);
            Assert.AreEqual(GlazePalette.GlassAlphaFor(90), clear.A);
            Assert.AreEqual((byte)117, matte.A);
            Assert.AreEqual(clear.WithAlpha(255), matte.WithAlpha(255));
            Assert.AreEqual(byte.MaxValue, TopBarMaterial.Backing(theme, 90, matte: true, hasGlass: false).A);
        }
    }

    [TestMethod]
    public void OppositeBackgroundsKeepOneThemeAndReadableDock()
    {
        foreach (var light in new[] { true, false })
        {
            var theme = GlazePalette.Create(light, null, null);
            foreach (var color in new[] { GlazeColor.White, GlazeColor.Black })
            {
                var sample = new GlassBackdrop(color, color, color);
                var panel = TopBarMaterial.PanelTheme(theme, sample);
                var (dock, opacity) = sample.Resolve(panel, 26);
                Assert.AreEqual(light, panel.IsLight);
                Assert.AreEqual(light, dock.IsLight);
                Assert.IsGreaterThanOrEqualTo(4.5, dock.TextPrimary.ContrastRatio(sample.Under(dock.Glass.WithAlpha(opacity)).Average));
            }
        }
    }
}
