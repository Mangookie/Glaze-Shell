using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed partial class Launcher
{
    private const string WebSetup = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    private const string WebKey = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    private bool checking;
    private readonly Label status = new Label { Left = 30, Top = 74, AutoSize = true };

    internal static bool ValidVersion(string value)
    {
        Version result;
        return Version.TryParse(value, out result) && result.Major > 0;
    }

    internal static bool HasWebView()
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        using (var registry = RegistryKey.OpenBaseKey(hive, RegistryView.Registry32))
        using (var key = registry.OpenSubKey(WebKey))
            if (key != null && ValidVersion(key.GetValue("pv") as string)) return true;
        return false;
    }

    internal static string MissingFile(string root)
    {
        foreach (var name in new[] { "GlazeShell.exe", "GlazeShell.dll", "GlazeShell.runtimeconfig.json",
            "GlazeShell.pri", "hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "Microsoft.UI.Xaml.dll",
            "Microsoft.WindowsAppRuntime.dll", "WebView2Loader.dll", "glaze-tasks.exe" })
            if (!File.Exists(Path.Combine(root, name))) return name;
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoTrust
    {
        public uint Size;
        public string Path;
        public IntPtr Handle, Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr Policy, Client;
        public uint UI, Revocation, Choice;
        public IntPtr File;
        public uint State;
        public IntPtr StateData, Url;
        public uint Flags, Context;
        public IntPtr Signature;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

    internal static bool MicrosoftSigned(string path)
    {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var info = new FileInfoTrust { Size = (uint)Marshal.SizeOf(typeof(FileInfoTrust)), Path = path };
        var ptr = Marshal.AllocHGlobal((int)info.Size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            var data = new TrustData { Size = (uint)Marshal.SizeOf(typeof(TrustData)), UI = 2,
                Choice = 1, File = ptr, Flags = 0x80 };
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return false;
            using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                return cert.GetNameInfo(X509NameType.SimpleName, false) == "Microsoft Corporation";
        }
        finally
        {
            Marshal.DestroyStructure(ptr, typeof(FileInfoTrust));
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static async Task InstallWebView()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var path = Path.Combine(Path.GetTempPath(), "Glaze-WebView-" + Guid.NewGuid().ToString("N") + ".exe");
        using (var client = new HttpClient())
        {
            client.Timeout = TimeSpan.FromSeconds(60);
            client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
            using (var response = await client.GetAsync(WebSetup))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage.RequestUri.Scheme != "https") throw new InvalidDataException();
                var bytes = await response.Content.ReadAsByteArrayAsync();
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await file.WriteAsync(bytes, 0, bytes.Length);
            }
        }
        try
        {
            await Task.Run(delegate
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!MicrosoftSigned(path)) throw new InvalidDataException("Не подтверждена подпись Microsoft.");
                    using (var process = Process.Start(new ProcessStartInfo(path, "/silent /install")
                        { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory }))
                    {
                        if (!process.WaitForExit(300000)) throw new TimeoutException("Установка ещё выполняется.");
                        if (!HasWebView()) throw new IOException("WebView2 не обнаружен после установки. Код " + process.ExitCode);
                    }
                }
            });
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private async Task LaunchAsync(string args)
    {
        if (checking) return;
        var missing = MissingFile(Root);
        if (missing != null)
        {
            MessageBox.Show("Отсутствует " + missing + ". Восстановите установку MSI или распакуйте ZIP полностью.", Text);
            return;
        }
        if (args.Length != 0) { Run(Shell, args); return; }
        checking = true;
        try
        {
            if (!HasWebView() && MessageBox.Show("Для веб-панелей нужен Microsoft Edge WebView2 Runtime. Скачать и установить его сейчас? При отказе Glaze запустится без веб-панелей.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            {
                status.Text = "Установка Microsoft Edge WebView2…";
                Enabled = false;
                await InstallWebView();
            }
        }
        catch (Exception ex)
        {
            if (IsDisposed || MessageBox.Show(ex.Message + "\nЗапустить без веб-панелей?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        }
        finally
        {
            checking = false;
            if (!IsDisposed) { Enabled = true; status.Text = "Рабочий стол и панели для Windows"; }
        }
        if (!IsDisposed) Run(Shell, args);
    }
}
