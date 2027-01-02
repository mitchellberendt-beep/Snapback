namespace Snapback.Capture;

/// <summary>One part of the picture. The first in a scene lies at the back, and later ones sit in front of it.</summary>
public sealed class Layer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8]; /// <summary>"display" or "camera". A capture card is a camera too.</summary>
    public string Kind { get; set; } = "camera"; public string Name { get; set; } = ""; public string Color { get; set; } = "#C27FD8"; public bool Show { get; set; } = true;
    /// <summary>Where it goes, as parts of the whole picture.</summary>
    public double X { get; set; } public double Y { get; set; } public double W { get; set; } = 1; public double H { get; set; } = 1; /// <summary>Fill cuts off what doesn't fit. Otherwise everything shows, and the rest of the space stays see-through.</summary>
    public bool Fill { get; set; } = true;
    /// <summary>For the display: "screen" for a whole monitor, or "window" for one program.</summary>
    public string Mode { get; set; } = "screen"; public string Monitor { get; set; } = ""; public string Exe { get; set; } = ""; public bool Pointer { get; set; } = true;
    public string Device { get; set; } = ""; /// <summary>Like 1920x1080@60. Empty lets Snapback choose.</summary>
    public string DeviceMode { get; set; } = ""; /// <summary>The sound input that belongs to the device: an id, "auto", or nothing.</summary>
    public string Sound { get; set; } = "";
    public bool Full => X <= 0.0001 && Y <= 0.0001 && W >= 0.9999 && H >= 0.9999; public Layer Copy(bool same) { var l = (Layer)MemberwiseClone(); if (!same) l.Id = Guid.NewGuid().ToString("N")[..8]; return l; }

    /// <summary>Where a picture of this shape lands, in pixels, and which part of it is used.</summary>
    public (double x, double y, double w, double h, double u0, double v0, double u1, double v1) Place(double sw, double sh, int cw, int ch)
    {
        double x = Math.Round(X * cw), y = Math.Round(Y * ch), w = Math.Max(2, Math.Round(W * cw)), h = Math.Max(2, Math.Round(H * ch)); if (sw <= 0 || sh <= 0) return (x, y, w, h, 0, 0, 1, 1); double want = sw / sh, have = w / h; if (Math.Abs(want / have - 1) < 0.004) return (x, y, w, h, 0, 0, 1, 1);
        if (Fill) { if (want > have) { double c = (1 - have / want) / 2; return (x, y, w, h, c, 0, 1 - c, 1); } else { double c = (1 - want / have) / 2; return (x, y, w, h, 0, c, 1, 1 - c); } }
        if (want > have) { double n = Math.Round(w / want); return (x, y + Math.Floor((h - n) / 2), w, n, 0, 0, 1, 1); } else { double n = Math.Round(h * want); return (x + Math.Floor((w - n) / 2), y, n, h, 0, 0, 1, 1); }
    }
}
/// <summary>One sound track in the saved file. The id says what it is for, and stays when it is renamed.</summary>
public sealed class Track { public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8]; public string Name { get; set; } = ""; public string Color { get; set; } = "#8A93A3"; public Track Copy() => (Track)MemberwiseClone(); }
public sealed class Scene
{
    /// <summary>Snapback shows eight tracks: the Full Mix and seven more.</summary>
    public const int Most = 7; public string Name { get; set; } = "My screen"; public List<Layer> Pics { get; set; } = []; public List<Track> Sounds { get; set; } = []; [System.Text.Json.Serialization.JsonIgnore] public Layer? Display => Pics.Find(l => l.Kind == "display");
    public static Layer NewDisplay() => new() { Id = "display", Kind = "display", Name = "Display", Color = "#4FB3D9" };
    public static Scene Fresh(string name) => new() { Name = name, Pics = [NewDisplay()], Sounds = [new() { Id = "game", Name = "Game sound", Color = "#58B889" }, new() { Id = "chat", Name = "Voice chat", Color = "#E0A458" }, new() { Id = "mic", Name = "Microphone", Color = "#E07A6B" }] };
    public Scene Copy(string name) => new() { Name = name, Pics = [.. Pics.Select(l => l.Copy(l.Kind == "display"))], Sounds = [.. Sounds.Select(t => t.Copy())] };
}
