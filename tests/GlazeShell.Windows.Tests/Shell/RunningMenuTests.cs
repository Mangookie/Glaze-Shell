using GlazeShell.Windows.Shell;
using GlazeShell.Windows.Win32;
using GlazeShell.Core.Models;
using System.Runtime.InteropServices;
using System.Globalization;

namespace GlazeShell.Windows.Tests.Shell;

[TestClass]
public sealed class RunningMenuTests
{
    [TestMethod]
    public void SubmenuRequiresStableParentAndChildIdentities()
    {
        var parent = new TrayRow("Пауза", true, null, true, "pauseSubMenu");
        var child = new TrayRow("2 часа", true, null, false, "pause");
        var choice = new TraySelection(10, [child], 0, new(10, [parent], 0));
        Assert.IsTrue(TraySnapshot.Valid(choice.Parent!, 10, [parent]));
        Assert.IsTrue(TraySnapshot.Valid(choice, 10, [child]));
        Assert.IsFalse(TraySnapshot.Valid(choice.Parent!, 10, [parent with { Submenu = false }]));
        Assert.IsFalse(TraySnapshot.Valid(choice, 10, [child with { Id = "other" }]));
        Assert.IsFalse(TraySnapshot.Valid(choice, 10, [child with { Check = true }]));
        Assert.IsFalse(TraySnapshot.Valid(choice, 10, [child with { Enabled = false }]));
    }

    [TestMethod]
    public void SelectionMustStillBeUniqueAndUnchanged()
    {
        var first = new TrayRow("Открыть", true, null, false);
        var last = new TrayRow("Выход", true, null, false);
        var selection = new TraySelection(122, [first, last], 1);
        Assert.IsTrue(TraySnapshot.Valid(selection, 122, [first, last]));
        Assert.IsFalse(TraySnapshot.Valid(selection, 123, [first, last]));
        Assert.IsFalse(TraySnapshot.Valid(selection, 122, [last, first]));
        Assert.IsFalse(TraySnapshot.Valid(selection, 122, [first, last with { Enabled = false }]));
        Assert.IsFalse(TraySnapshot.Valid(selection, 122, [first]));
        Assert.IsFalse(TraySnapshot.Valid(new(122, [last, last], 0), 122, [last, last]));
    }

    [DllImport("user32.dll")]
    private static extern nint GetSystemMenu(nint hwnd, bool revert);

    [TestMethod]
    public void ReadWindowExtensionAndRejectStaleCommand()
    {
        var hwnd = User32.CreateWindowExW(0, "STATIC", "Test", 0x00CF0000, 0, 0, 100, 100, 0, 0, 0, 0);
        Assert.AreNotEqual(nint.Zero, hwnd);
        Func<bool>? invoke;
        try
        {
            var popup = User32.CreatePopupMenu();
            Assert.IsTrue(User32.AppendMenuW(GetSystemMenu(hwnd, false), 0x10, popup, "&Test"));
            Assert.IsTrue(User32.AppendMenuW(popup, 8, 201, "Пункт"));
            Assert.IsTrue(User32.AppendMenuW(popup, 3, 202, "Недоступно"));
            var window = new WindowInfo(hwnd.ToString("X", CultureInfo.InvariantCulture), "Test", Environment.ProcessId);
            var entries = WindowCommands.Read(window).Single(c => c.Title == "Test").Children!;
            Assert.AreEqual("Пункт", entries[0].Title);
            Assert.IsTrue(entries[0].Checked);
            Assert.IsFalse(entries[1].Enabled);
            invoke = entries[0].Invoke;
            Assert.IsTrue(invoke!());
        }
        finally { User32.DestroyWindow(hwnd); }
        Assert.IsFalse(invoke());
    }

    [TestMethod]
    [DataRow("Telegram Desktop", "Telegram.exe", true)]
    [DataRow(" Telegram Desktop (11)", "Telegram.exe", true)]
    [DataRow(" Telegram Desktop (Beta)", "Telegram.exe", false)]
    [DataRow(" ChatGPT", "ChatGPT.exe", true)]
    [DataRow("Telegram: 4 сообщения", "telegram.exe", true)]
    [DataRow("Telegram Beta", "Telegram.exe", false)]
    [DataRow("OneDrive - Personal\nОбновлено", "OneDrive.exe", true)]
    [DataRow("Google Chrome", "chrome.exe", true)]
    [DataRow("Google Chrome Canary", "chrome.exe", false)]
    [DataRow("", "chrome.exe", false)]
    public void MatchIcon(string caption, string exe, bool expected) =>
        Assert.AreEqual(expected, NotificationMenu.Matches(caption, @"C:\Apps\" + exe, null));

    [TestMethod]
    [DataRow(" Tailscale: Connected", "tailscale-ipn.exe", "Tailscale")]
    [DataRow("Связь с телефоном — Подключено", "PhoneExperienceHost.exe", "Связь с телефоном")]
    public void MatchCatalogName(string caption, string exe, string name) =>
        Assert.IsTrue(NotificationMenu.Matches(caption, @"C:\Apps\" + exe, name));

    [TestMethod]
    public void PreserveLiteralAmpersands() =>
        Assert.AreEqual("Файл & папка", WindowCommands.Clean("&Файл && папка\tCtrl+F"));
}
