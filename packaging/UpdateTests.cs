using System;

internal static class UpdateTests
{
    private static void Main()
    {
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
