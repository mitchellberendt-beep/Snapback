using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Snapback.Capture;

/// <summary>The name people know a program by. Game files are often called things like RuntimeClient-WinGDK-Shipping.exe.</summary>
public static class Names
{
    static readonly Dictionary<string, string> _got = new(StringComparer.OrdinalIgnoreCase);
    public static string Of(string exe, string path, string title)
    {
        string key = path == "" ? exe + "|" + title : path; lock (_got) if (_got.TryGetValue(key, out var g)) return g; string n = "";
        try { n = Xbox(path) ?? Steam(path) ?? Epic(path) ?? ""; if (n == "" && path != "") { var v = FileVersionInfo.GetVersionInfo(path); n = new[] { v.FileDescription, v.ProductName }.Select(x => x?.Trim() ?? "").FirstOrDefault(x => x.Length > 1 && !Dull(x)) ?? ""; } } catch { }
        if (n == "") n = Folder(path) ?? (title != "" && title.Length < 60 ? title : ""); if (n == "") return Path.GetFileNameWithoutExtension(exe); lock (_got) return _got[key] = n;
    }
    /// <summary>Names a game engine fills in by itself, which say nothing about the game.</summary>
    static bool Dull(string s) => Regex.IsMatch(s, @"bootstrap|shipping|^unreal|^unity|^ue[45]|^game$|client-|\.exe$|^application$|crash", RegexOptions.IgnoreCase);
    static string? After(string path, string mark) { int i = path.IndexOf(mark, StringComparison.OrdinalIgnoreCase); if (i < 0) return null; var r = path[(i + mark.Length)..]; int j = r.IndexOf('\\'); return j > 0 ? r[..j] : null; }
    static string? Folder(string p) => After(p, @"\Epic Games\") ?? After(p, @"\Riot Games\") ?? After(p, @"\EA Games\") ?? After(p, @"\GOG Games\") ?? After(p, @"\GOG Galaxy\Games\") ?? After(p, @"\Rockstar Games\") ?? After(p, @"\Ubisoft Game Launcher\games\");
    static string? Xbox(string p)
    {
        if (After(p, @"\XboxGames\") is not { } dir) return null; try { var f = p[..(p.IndexOf(@"\XboxGames\", StringComparison.OrdinalIgnoreCase) + 11)] + dir + @"\Content\MicrosoftGame.config"; if (File.Exists(f) && Regex.Match(File.ReadAllText(f), "DefaultDisplayName=\"([^\"]+)\"") is { Success: true } m && !m.Groups[1].Value.StartsWith("ms-resource")) return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value); } catch { } return dir;
    }
    static string? Steam(string p)
    {
        if (After(p, @"\steamapps\common\") is not { } dir) return null; try { foreach (var f in Directory.EnumerateFiles(p[..(p.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) + 10)], "appmanifest_*.acf")) { var t = File.ReadAllText(f); string V(string k) => Regex.Match(t, "\"" + k + "\"\\s+\"([^\"]*)\"").Groups[1].Value; if (V("installdir").Equals(dir, StringComparison.OrdinalIgnoreCase) && V("name") != "") return V("name"); } } catch { } return dir;
    }
    static string? Epic(string p)
    {
        var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests"); if (p == "" || !Directory.Exists(d)) return null;
        foreach (var f in Directory.EnumerateFiles(d, "*.item")) try { using var j = JsonDocument.Parse(File.ReadAllText(f)); if (j.RootElement.GetProperty("InstallLocation").GetString() is { Length: > 3 } at && p.StartsWith(at.Replace('/', '\\').TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return j.RootElement.GetProperty("DisplayName").GetString(); } catch { } return null;
    }
}

/// <summary>Picture choices.</summary>
public sealed class Quality
{
    public string Preset { get; set; } = "High"; public int Height { get; set; } public int Fps { get; set; } = 60; public string Codec { get; set; } = "hevc"; public int Level { get; set; } = 18; public int MaxMbps { get; set; } = 150;
    public static readonly (string name, int level, string speed, int max, string about)[] Presets = [("Performance", 26, "p3", 60, "smallest files"), ("Balanced", 22, "p4", 100, "looks very good"), ("High", 18, "p4", 150, "very hard to tell from the game"), ("Near-lossless", 14, "p5", 250, "for heavy editing")];
    public string Speed => Presets.FirstOrDefault(p => p.name == Preset).speed ?? "p4";
    /// <summary>Megabytes a minute for busy gameplay, from measured Rematch footage at 1440p60: 21, 34, 57 and 90 Mbit/s at levels 26, 22, 18 and 14.</summary>
    public double MbPerMinute(int w, int h)
    {
        double[] x = [14, 18, 22, 26], y = [90, 57, 34, 21]; double l = Level, m; if (l <= 14) m = 90 * Math.Pow(1.14, 14 - l); else if (l >= 26) m = 21 * Math.Pow(0.88, l - 26); else { int i = (int)((l - 14) / 4); m = y[i] * Math.Pow(y[i + 1] / y[i], (l - x[i]) / 4); }
        if (Height > 0) { w = (int)(w * (double)Height / h); h = Height; } m *= Math.Pow(w * (double)h / (2560 * 1440), 0.75) * Math.Pow(Fps / 60.0, 0.7) * (Codec == "h264" ? 1.15 : 1); return Math.Min(m, MaxMbps) * 7.5 + 14;
    }
}
