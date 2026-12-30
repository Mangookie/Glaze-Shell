using GlazeShell.Core.Models;
using GlazeShell.Core.Settings;
using GlazeShell.Data.Serialization;

namespace GlazeShell.Data.Tests;

[TestClass]
public sealed class ShellPreferencesTests
{
    [TestMethod]
    public void ChoicesSurviveUnrelatedEditAndStorage()
    {
        var settings = UserSettingsEditor.With(UserSettings.CreateDefault(), windowsPowerShell: true,
            windowsExplorer: true, searchKey: "Ctrl+Shift+K", magnification: 35, popupSpeed: 170);
        var doc = SettingsDocument.FromSettings(UserSettingsEditor.With(settings, reduceMotion: true));
        Assert.IsTrue(SettingsDocumentMapper.TryMap(doc, out var saved, out _));
        Assert.IsNotNull(saved);
        Assert.IsTrue(saved.WindowsExplorer);
        Assert.IsTrue(saved.WindowsPowerShell);
        Assert.AreEqual("Ctrl+Shift+K", saved.SearchKey);
        Assert.AreEqual(35, saved.Magnification);
        Assert.AreEqual(170, saved.PopupSpeed);
    }

    [TestMethod]
    public void LegacySettingsUseGlanceAndGlazeExplorer()
    {
        Assert.IsTrue(SettingsDocumentMapper.TryMap(new SettingsDocument(), out var saved, out _));
        Assert.IsNotNull(saved);
        Assert.IsFalse(saved.WindowsExplorer);
        Assert.IsFalse(saved.WindowsPowerShell);
        Assert.AreEqual("Ctrl+K", saved.SearchKey);
        Assert.AreEqual(100, saved.Magnification);
        Assert.AreEqual(100, saved.PopupSpeed);
    }
}
