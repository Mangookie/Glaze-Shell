using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed partial class Launcher : Form
{
    private const string Preferences = @"Software\GlazeShell\Preferences";
    private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string Shell = Path.Combine(Root, "GlazeShell.exe");
    private static readonly string Startup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Glaze Shell (Startup).lnk");

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.Run(new Launcher());
    }

    private Launcher()
    {
        Text = "Glaze Shell";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(245, 247, 255);
        ForeColor = Color.FromArgb(29, 39, 68);
        ClientSize = new Size(460, 365);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        Controls.Add(new Label { Text = "Glaze Shell", AutoSize = true, Left = 25, Top = 19,
            Font = new Font("Segoe UI", 24, FontStyle.Bold) });
        Controls.Add(new Label { Text = "Рабочий стол и панели для Windows", AutoSize = true, Left = 30, Top = 74 });
        Add("Запустить Glaze Shell", 116, "", true);
        Add("Безопасный запуск без панелей", 171, "--safe-mode", false);
        Add("Восстановить интерфейс Windows", 226, "--restore-ui", false);
        var startup = new CheckBox { Text = "Запускать при входе в Windows", AutoSize = true,
            Left = 31, Top = 289, Checked = File.Exists(Startup) };
        startup.Click += delegate
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link = shell.CreateShortcut(Startup);
                if (File.Exists(Startup) && !string.Equals(link.TargetPath, Shell, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Ярлык автозапуска принадлежит другой установке.");
                if (startup.Checked)
                {
                    link.TargetPath = Shell;
                    link.Arguments = "--login";
                    link.WorkingDirectory = Root;
                    link.Save();
                }
                else File.Delete(Startup);
                if (string.Equals(Root.TrimEnd('\\'), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Glaze Shell"), StringComparison.OrdinalIgnoreCase))
                {
                    using (var preferences = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Preferences))
                    {
                        if (startup.Checked) preferences.DeleteValue("DisableStartup", false);
                        else preferences.SetValue("DisableStartup", "yes");
                    }
                }
            }
            catch (Exception ex) { startup.Checked = File.Exists(Startup); MessageBox.Show(ex.Message, Text); }
        };
        Controls.Add(startup);
        var help = new LinkLabel { Left = 31, Top = 323, AutoSize = true, Text = "Инструкция и сочетания клавиш" };
        help.LinkClicked += delegate { Run(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + Path.Combine(Root, "Guide.txt") + "\""); };
        Controls.Add(help);
        var releases = new LinkLabel { Left = 300, Top = 323, AutoSize = true, Text = "Обновления" };
        releases.LinkClicked += async delegate { await UpdateAsync(releases, false); };
        if (Installed)
        {
            ClientSize = new Size(460, 405);
            var automatic = new CheckBox { Text = "Обновлять при открытии лаунчера", AutoSize = true,
                Left = 31, Top = 359, Checked = AutoUpdate };
            automatic.Click += delegate
            {
                try
                {
                    using (var preferences = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Preferences))
                        preferences.SetValue("AutoUpdate", automatic.Checked ? "yes" : "no");
                }
                catch (Exception ex) { automatic.Checked = AutoUpdate; MessageBox.Show(ex.Message, Text); }
            };
            Controls.Add(automatic);
            Shown += async delegate { if (automatic.Checked) await UpdateAsync(releases, true); };
        }
        Controls.Add(releases);
        if (File.Exists(Shell)) Text += "  " + FileVersionInfo.GetVersionInfo(Shell).FileVersion;
    }

    private void Add(string title, int y, string args, bool primary)
    {
        var button = new Button { Left = 30, Top = y, Size = new Size(400, 45), Text = title,
            BackColor = primary ? Color.FromArgb(59, 85, 219) : Color.White,
            ForeColor = primary ? Color.White : ForeColor, FlatStyle = FlatStyle.Flat };
        button.FlatAppearance.BorderSize = 0;
        button.Click += delegate { Run(Shell, args); };
        Controls.Add(button);
    }

    private void Run(string file, string args)
    {
        try
        {
            using (Process.Start(new ProcessStartInfo(file, args) { WorkingDirectory = Root, UseShellExecute = false })) { }
            if (file == Shell) Close();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, Text); }
    }
}
