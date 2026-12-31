using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed partial class Launcher
{
    private const string Releases = "https://github.com/Mangookie/Glaze-Shell/releases";
    private const string Latest = "https://api.github.com/repos/Mangookie/Glaze-Shell/releases/latest";
    private static bool Installed
    {
        get
        {
            return string.Equals(Root.TrimEnd('\\'), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Glaze Shell"), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool AutoUpdate
    {
        get
        {
            using (var preferences = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Preferences))
                return preferences != null && object.Equals("yes", preferences.GetValue("AutoUpdate"));
        }
    }

    internal static string SelectUpdate(string json, Version installed, out string digest, out string version)
    {
        digest = version = null;
        var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        if (!object.Equals(data["draft"], false) || !object.Equals(data["prerelease"], false)) return null;
        var tag = (string)data["tag_name"];
        Version next;
        if (!tag.StartsWith("v", StringComparison.Ordinal) || !Version.TryParse(tag.Substring(1), out next) ||
            next.Build < 0 || next.Revision >= 0 || tag != "v" + next || next <= installed) return null;
        version = next.ToString();
        var name = "GlazeShell-" + version + "-win-x64.msi";
        var expected = Releases + "/download/" + tag + "/" + name;
        foreach (Dictionary<string, object> asset in (System.Collections.IEnumerable)data["assets"])
        {
            if (!object.Equals(asset["name"], name) || !object.Equals(asset["browser_download_url"], expected)) continue;
            digest = asset["digest"] as string;
            if (digest != null && digest.Length == 71 && digest.StartsWith("sha256:", StringComparison.Ordinal)) return expected;
        }
        throw new InvalidDataException("Нет проверяемого MSI для этой версии.");
    }

    private async Task UpdateAsync(LinkLabel link, bool automatic)
    {
        if (!link.Enabled || checking) return;
        link.Enabled = false;
        link.Text = "Проверка…";
        string path = null;
        try
        {
            if (!Installed)
            {
                Process.Start(new ProcessStartInfo(Releases) { UseShellExecute = true });
                return;
            }
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromMinutes(3);
                client.MaxResponseContentBufferSize = 1024 * 1024;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("GlazeShell-Launcher/1");
                using (var response = await client.GetAsync(Latest))
                {
                    if (IsDisposed) return;
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        if (!automatic) MessageBox.Show("Стабильный выпуск пока недоступен.", Text);
                        return;
                    }
                    response.EnsureSuccessStatusCode();
                    string digest, version;
                    var url = SelectUpdate(await response.Content.ReadAsStringAsync(),
                        new Version(FileVersionInfo.GetVersionInfo(Shell).FileVersion), out digest, out version);
                    if (url == null)
                    {
                        if (!automatic) MessageBox.Show("Нет более новой стабильной версии.", Text);
                        return;
                    }
                    if (!automatic && MessageBox.Show("Загрузить и установить Glaze Shell " + version + "?", Text,
                        MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    if (Process.GetProcessesByName("GlazeShell").Length != 0)
                    {
                        if (!automatic) MessageBox.Show("Завершите Glaze Shell через трей и повторите проверку.", Text);
                        return;
                    }
                    link.Text = "Загрузка…";
                    path = Path.Combine(Path.GetTempPath(), "Glaze-" + Guid.NewGuid().ToString("N") + ".msi");
                    using (var download = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                    {
                        download.EnsureSuccessStatusCode();
                        if (download.RequestMessage.RequestUri.Scheme != "https") throw new InvalidDataException();
                        using (var input = await download.Content.ReadAsStreamAsync())
                        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 81920, true))
                        using (var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(4)))
                        {
                            var buffer = new byte[81920];
                            int count;
                            while ((count = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) > 0)
                            {
                                if (IsDisposed || file.Length + count > 512L * 1024 * 1024) throw new InvalidDataException();
                                await file.WriteAsync(buffer, 0, count, timeout.Token);
                            }
                            file.Position = 0;
                            var hash = await Task.Run(delegate
                            {
                                using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                            });
                            if (!string.Equals("sha256:" + hash, digest, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("Контрольная сумма MSI не совпала.");
                        }
                    }
                    if (IsDisposed || checking || Process.GetProcessesByName("GlazeShell").Length != 0 || (automatic && !AutoUpdate)) return;
                    using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                        "/i \"" + path + "\" /passive /norestart") { UseShellExecute = false })) { }
                    path = null;
                    Close();
                }
            }
        }
        catch (Exception ex)
        {
            if (!automatic && !IsDisposed) MessageBox.Show("Обновление недоступно. " + ex.Message, Text);
        }
        finally
        {
            if (path != null) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            if (!IsDisposed) { link.Enabled = true; link.Text = "Обновления"; }
        }
    }
}
