using GlazeShell.Core.Models;
using GlazeShell.Core.Settings;
using GlazeShell.Data.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GlazeShell.Data.Tests;

[TestClass]
public sealed class ShellStyleTests
{
    [TestMethod]
    public void UpgradeWithoutNewFieldsPreservesExistingPreferences()
    {
        var document = SettingsDocument.FromSettings(new UserSettings(searchKey: "Alt+Space", magnification: 45));
        document.Keys = null;
        document.Finish = null;
        Assert.IsTrue(SettingsDocumentMapper.TryMap(document, out var settings, out _));
        Assert.AreEqual(new ShellKeys(), settings!.Keys);
        Assert.AreEqual(new DockFinish(), settings.Finish);
        Assert.AreEqual("Alt+Space", settings.SearchKey);
        Assert.AreEqual(45, settings.Magnification);
    }

    [TestMethod]
    public void ResetDockPreservesKeyboardBindings()
    {
        var settings = new UserSettings(keys: new ShellKeys("Ctrl+Alt+9"), finish: new DockFinish(3, 10, 4, 9, false));
        var reset = SettingsCatalog.Reset(settings, SettingsCatalog.DockPageId);
        Assert.AreEqual(new DockFinish(), reset.Finish);
        Assert.AreEqual(settings.Keys, reset.Keys);
    }

    [TestMethod]
    public void FinishAndKeysSurviveEditsAndStorage()
    {
        var keys = new ShellKeys("Ctrl+Alt+9", "Off", "Ctrl+Shift+F");
        var finish = new DockFinish(35, 92, 3, 170, false);
        var source = new UserSettings(keys: keys, finish: finish);
        var edited = UserSettingsEditor.With(source, popupSpeed: 130);
        Assert.IsTrue(SettingsDocumentMapper.TryMap(SettingsDocument.FromSettings(edited), out var mapped, out _));
        Assert.AreEqual(keys, mapped!.Keys);
        Assert.AreEqual(finish, mapped.Finish);
        Assert.IsTrue(SettingsImpacts.Between(new(), edited).HasFlag(SettingsImpact.DockMaterial));
    }

    [TestMethod]
    public void InvalidOverridesCannotRegisterBareOrDuplicateKeys()
    {
        Assert.IsFalse(ShellKeys.Valid("G"));
        Assert.IsFalse(ShellKeys.Valid("Ctrl+Alt+GG"));
        Assert.IsFalse(new ShellKeys("Ctrl+Alt+D").IsValid());
        Assert.IsTrue(new ShellKeys("Off", "Off", "Off").IsValid());
        Assert.AreEqual(new DockFinish(40, 0, 12, 200), new DockFinish(99, -10, 999, 300).Normalize());
    }
}
