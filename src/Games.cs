using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Snapback;

/// <summary>A kind of game, with its own colour.</summary>
public sealed record GameKind(string Name, string Color) { public Brush Brush { get; } = Ui.B(Color); }

/// <summary>Game tags: which games there are, what kind each is, and which were played or tagged most recently.</summary>
public static class Games
{
    public static readonly GameKind[] Kinds = [new("FPS", "#F0645A"), new("Battle royale", "#F2A33A"), new("Extraction shooter", "#2FC4B2"), new("Sports & racing", "#4FA3FF"), new("Co-op", "#5CCB6B"), new("Party", "#F27BB5"), new("RPG", "#A97BFF"), new("Survival & building", "#B9CC4A"), new("Strategy & cards", "#7C8CFF"), new("Fighting & action", "#E0584F"), new("Capture Card", "#E4B363"), new("Other", "#97A1B3")];
    static readonly (string kind, string[] names)[] List =
    [   // The first names in each row are the ones this was made for. After | are other names people use for the same game.
        ("FPS", ["The Finals", "Call of Duty|COD|Black Ops|Modern Warfare|MW3|BO6|BO7", "Counter-Strike 2|CS2|CSGO", "Valorant", "Battlefield 6|BF6", "Overwatch|OW2|Overwatch 2", "Marvel Rivals", "Rainbow Six Siege|R6|Siege", "Halo|Halo Infinite", "Destiny 2", "Deadlock", "Team Fortress 2|TF2", "Splitgate 2"]),
        ("Battle royale", ["Fortnite", "Apex Legends|Apex", "Warzone|Call of Duty Warzone", "PUBG|PUBG Battlegrounds", "Fall Guys"]),
        ("Extraction shooter", ["ARC Raiders", "Marathon", "Escape from Tarkov|Tarkov|EFT", "Hunt: Showdown|Hunt Showdown 1896", "Delta Force", "Dark and Darker"]),
        ("Sports & racing", ["Rematch", "NBA 2K|2k24|2k25|2k26|2k27|NBA 2K24|NBA 2K25|NBA 2K26|NBA 2K27", "Golf with Friends|Golf with Your Friends", "Rocket League|RL", "EA Sports FC|FC 26|FC 27|FIFA", "Madden NFL|Madden", "Forza Horizon|Forza", "Mario Kart World|Mario Kart"]),
        ("Co-op", ["Helldivers 2|Helldivers", "Peak", "Elden Ring Nightreign|ER NR|Nightreign", "Deep Rock Galactic|DRG", "Lethal Company", "R.E.P.O.|REPO", "Left 4 Dead 2|L4D2", "Sea of Thieves", "Killing Floor 3", "Split Fiction", "Phasmophobia"]),
        ("Party", ["Meccha Chameleon|Meccha", "Gamble with Friends|Gamble with Your Friends", "Among Us", "Jackbox|Jackbox Party Pack", "Pummel Party", "Lockdown Protocol", "Content Warning"]),
        ("RPG", ["Expedition 33|Clair Obscur|Clair Obscur Expedition 33", "Elden Ring", "Baldur's Gate 3|BG3", "Diablo IV|Diablo 4", "Path of Exile 2|POE2", "Monster Hunter Wilds", "Cyberpunk 2077|Cyberpunk", "World of Warcraft|WoW"]),
        ("Survival & building", ["Minecraft", "Grounded 2|Grounded", "Rust", "ARK|ARK Survival Ascended", "Terraria", "Valheim", "Palworld", "Roblox", "GTA V|GTA Online|GTA 5", "Red Dead Redemption 2|RDR2"]),
        ("Strategy & cards", ["Slay the Spire 2|STS|STS2|Slay the Spire", "League of Legends|LoL", "Dota 2", "Balatro", "Teamfight Tactics|TFT", "Hearthstone", "Civilization VII|Civ 7"]),
        ("Fighting & action", ["Phantom Blade Zero", "Street Fighter 6|SF6", "Tekken 8", "Super Smash Bros.|Smash|SSBU", "Hollow Knight: Silksong|Silksong", "Hades II|Hades 2"]),
        ("Capture Card", ["Switch 2|Switch"]), ("Other", ["Other"])
    ];
    static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    static readonly Dictionary<string, (string name, string kind)> Known = List.SelectMany(l => l.names.SelectMany(n => n.Split('|').Select(a => (a, main: n.Split('|')[0], l.kind)))).GroupBy(x => Norm(x.a)).ToDictionary(g => g.Key, g => (g.First().main, g.First().kind));

    /// <summary>The usual name of a game, squeezed to letters and numbers: "2k24" and "NBA 2K25" are both "nba2k".</summary>
    public static string Id(string name) => Known.TryGetValue(Norm(name), out var x) ? Norm(x.name) : Norm(name);
    /// <summary>The game on the list that a program's name stands for, or nothing. "Rematch Demo" still counts as Rematch, but a short name has to be the same.</summary>
    public static string? Match(string name) { var n = Norm(name); if (n == "" || n == "other") return null; if (Known.TryGetValue(n, out var x)) return x.name; var k = Known.Keys.Where(k => k.Length >= 7 && n.StartsWith(k)).MaxBy(k => k.Length); return k is null ? null : Known[k].name; }
    public static GameKind? KindOrNull(string name) { lock (L) { string? k = Settings.Current.TagKinds.TryGetValue(name, out var own) ? own : Known.TryGetValue(Norm(name), out var x) ? x.kind : null; return Kinds.FirstOrDefault(v => v.Name == k); } }
    public static GameKind Kind(string name) => KindOrNull(name) ?? Kinds[^1];
    static readonly object L = new(); static List<Entry>? _ranked; static Games() => Library.I.Changed += () => _ranked = null;
    /// <summary>The tag a clip carries: the one you gave it, or else the game OBS recorded or the folder it is in.</summary>
    public static string? For(string path, ClipRecord? r, List<string> dirs)
    {
        if (r?.Tag is { } t) return t.Length > 0 ? t : null; if (r?.Game is not null && Library.FolderFor(r, dirs) is { exists: true } f) return Path.GetFileName(f.dir);
        var root = Settings.Current.LibraryRoot.TrimEnd('\\'); if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) { var rel = path[(root.Length + 1)..]; int c = rel.IndexOf('\\'); if (c > 0) return rel[..c]; }
        return r?.Game is { } g ? Recents.Spaced(g) : null;
    }
    /// <summary>Mine is false for popular games you have no clips or tags for yet.</summary>
    public sealed record Entry(string Name, GameKind Kind, long Last, bool Mine = true);
    /// <summary>Every tag, the most recently recorded or tagged first, then your other folders, then popular games.</summary>
    public static List<Entry> Ranked()
    {
        if (_ranked is { } done) return done; var s = Settings.Current; var dirs = Library.GameDirs(); var last = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in dirs) last[Path.GetFileName(d)] = 0; KeyValuePair<string, long>[] used; lock (L) { foreach (var k in s.TagKinds.Keys) last.TryAdd(k, 0); used = s.TagUsed.ToArray(); }
        try { foreach (var f in Library.Videos(s.LibraryRoot)) if (For(f.FullName, Library.I.Peek(f.FullName) ?? new ClipRecord { Game = Library.TagOf(f.Name) }, dirs) is { } n) last[n] = Math.Max(last.GetValueOrDefault(n), f.LastWriteTimeUtc.Ticks); } catch (Exception e) { Log.Write("tags: " + e.Message); }
        foreach (var (n, w) in used) last[n] = Math.Max(last.GetValueOrDefault(n), w);
        var have = last.Keys.Select(Id).ToHashSet(); var l = last.Select(k => new Entry(k.Key, Kind(k.Key), k.Value)).OrderBy(e => e.Name == "Other").ThenByDescending(e => e.Last).ThenBy(e => e.Name).ToList();
        foreach (var (_, names) in List) foreach (var n in names) { var m = n.Split('|')[0]; if (m != "Other" && m != "Switch 2" && have.Add(Norm(m))) l.Add(new(m, Kind(m), 0, false)); } return _ranked = l;
    }
    public static void Set(string path, string? tag)
    {
        var r = Library.I.Get(path); r.Tag = tag; if (!string.IsNullOrEmpty(tag)) { lock (L) { Settings.Current.TagUsed[tag] = DateTime.UtcNow.Ticks; Settings.Current.Save(); } } Library.I.Touch();
    }

    public static void SetKind(string tag, GameKind k) { lock (L) Settings.Current.TagKinds[tag] = k.Name; _ranked = null; }
    static readonly string[] MarkColors = ["#F2C14E", "#5CCB6B", "#C77DFF", "#4FC3F7", "#FF8A5C", "#F27BB5", "#8FA3FF"];
    public static string MarkColor(string m) { int i = Settings.Current.Marks.IndexOf(m); return MarkColors[(i < 0 ? 6 : i) % MarkColors.Length]; }
    static readonly Dictionary<string, Brush> Brushed = []; public static Brush MarkBrush(string m) { var c = MarkColor(m); lock (Brushed) { if (Brushed.TryGetValue(c, out var b)) return b; b = Ui.B(c); if (b.CanFreeze) b.Freeze(); return Brushed[c] = b; } }
    public static void Mark(string path, string m) { var r = Library.I.Get(path); var l = r.Marks.ToList(); if (!l.Remove(m)) l.Add(m); r.Marks = l; Library.I.Touch(); }
    /// <summary>A menu line that can be switched on and off without closing the menu, so several can be picked.</summary>
    public static MenuItem Pick(string text, Brush color, Func<bool> on, Action flip)
    {
        var m = new MenuItem { Header = text, StaysOpenOnClick = true }; void Draw() { bool o = on(); m.Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = color, BorderThickness = new Thickness(1.5), Background = o ? color : Brushes.Transparent, Child = o ? new TextBlock { Text = "\uE73E", FontFamily = Ui.Icons, FontSize = 9, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null }; } Draw(); m.Click += (_, _) => { flip(); Draw(); }; return m;
    }
    public static MenuItem Dot(MenuItem m, GameKind k, bool on) { m.Icon = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(4), Background = k.Brush, BorderBrush = Brushes.White, BorderThickness = new Thickness(on ? 2 : 0) }; return m; }
    /// <summary>Recent tags on top, then every kind of game with yours first.</summary>
    public static List<object> Menu(string? now, Action<string> pick, int recent = 7)
    {
        var all = Ranked(); var l = all.Where(e => e.Last > 0).Take(recent).Select(e => (object)Dot(Ui.Item("", e.Name, null, () => pick(e.Name)), e.Kind, e.Name == now)).ToList(); if (l.Count > 0) l.Add(new Separator());
        foreach (var k in Kinds) { var of = all.Where(e => e.Kind == k).ToList(); if (of.Count > 0) l.Add(Dot(Ui.Sub("", k.Name, of.Select(e => (object)Dot(Ui.Item("", e.Name, null, () => pick(e.Name)), k, e.Name == now))), k, false)); } return l;
    }
}
