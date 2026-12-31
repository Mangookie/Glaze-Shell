using System;

internal static class UpdateTests
{
    [STAThread]
    private static void Main(string[] args)
    {
        using (var form = (Launcher)Activator.CreateInstance(typeof(Launcher), true))
        {
            form.CreateControl();
            var buttons = 0;
            foreach (System.Windows.Forms.Control control in form.Controls)
                if (control is System.Windows.Forms.Button) buttons++;
            if (buttons != 3) throw new Exception("Launcher actions missing");
        }
        if (Launcher.ValidVersion(null) || Launcher.ValidVersion("0.0.0.0") || Launcher.ValidVersion("bad") ||
            !Launcher.ValidVersion("134.0.1.0")) throw new Exception("Runtime detection");
        if (Launcher.MicrosoftSigned(typeof(UpdateTests).Assembly.Location)) throw new Exception("Unsigned executable trusted");
        if (args.Length > 1)
        {
            using (System.IO.File.OpenRead(args[1]))
                if (!Launcher.MicrosoftSigned(args[1])) throw new Exception("Microsoft installer signature rejected");
            Console.WriteLine("Microsoft installer signature accepted");
        }
        if (Launcher.MissingFile(args[0]) != null) throw new Exception(Launcher.MissingFile(args[0]));
        if (Launcher.MissingFile(args[0] + ".missing") == null) throw new Exception("Missing payload");
        Console.WriteLine("WebView2 installed: " + Launcher.HasWebView());
        const string pattern = @"{""draft"":false,""prerelease"":false,""tag_name"":""v1.2.3"",""assets"":[{""name"":""GlazeShell-1.2.3-win-x64.msi"",""browser_download_url"":""https://github.com/Mangookie/Glaze-Shell/releases/download/v1.2.3/GlazeShell-1.2.3-win-x64.msi"",""digest"":""sha256:HASH""}]}";
        var json = pattern.Replace("HASH", new string('a', 64));
        string digest, version;
        var current = new Version("0.1.1.0");
        if (Launcher.SelectUpdate(json, current, out digest, out version) == null || version != "1.2.3") throw new Exception();
        if (Launcher.SelectUpdate(json, new Version("1.2.3.0"), out digest, out version) != null) throw new Exception();
        if (Launcher.SelectUpdate(json.Replace("false", "true"), current, out digest, out version) != null) throw new Exception();
        foreach (var invalid in new[] { pattern, json.Replace("github.com", "example.org"), json.Replace("win-x64", "win-x86") })
        {
            try { Launcher.SelectUpdate(invalid, current, out digest, out version); }
            catch (System.IO.InvalidDataException) { continue; }
            throw new Exception();
        }
        Console.WriteLine("Update checks passed");
    }
}
