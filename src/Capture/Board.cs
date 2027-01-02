using System.IO;
using System.Runtime.InteropServices;
using System.Text;
namespace Snapback.Capture;

/// <summary>A monitor that can be recorded whole.</summary>
public sealed record Display(string Id, string Name, int W, int H, bool Primary, bool Hdr, double White)
{
    public override string ToString() => $"{Name}, {W} x {H}{(Primary ? ", main monitor" : "")}{(Hdr ? ", HDR" : "")}";
}

/// <summary>
/// Puts the picture together: a whole monitor or one window at the back, and webcams and capture cards where the scene has them.
/// The monitor is read the way OBS's Display Capture does: Windows' desktop duplication at full HDR precision, OBS's own formula for turning HDR
/// into normal colour, and OBS's own steps into video colour. All of it runs on the graphics card, and the finished picture goes to the encoder.
/// </summary>
public sealed unsafe class Board : IDisposable
{
    /// <summary>OBS's "SDR White Level". This PC's OBS has 300, which is also what OBS starts with.</summary>
    public const double ObsWhite = 300;
    nint _dev, _ctx, _out, _dup, _src, _srcView, _y, _uv, _yView, _uvView, _cs, _cs2, _cb, _p, _pView; readonly nint[] _sy = new nint[Deep], _suv = new nint[Deep], _sp = new nint[2]; const int Deep = 5; uint _fmt; int _tw, _th, _rot; double _white = 80; readonly string _id; readonly Shot? _shot; readonly bool _obs;
    public double Ratio => W / (double)Math.Max(1, H); public int W, H, PW, PH; readonly int _fps; volatile bool _stop; public long T0, Frames, Repeats, Late; public double LongestGapMs; public long Gaps; public string Problem = ""; volatile Layer[] _lay;
    /// <summary>Gets the small picture for the Capture tab, as long as somebody is looking.</summary>
    public Action<byte[], int, int>? Seen; public volatile bool Watched;

    /// <param name="d">The monitor, when the scene shows one.</param><param name="w">The window, when it shows one instead.</param>
    public Board(Display? d, Win.App? w, IEnumerable<Layer> layers, int height, int fps, bool obs = true)
    {
        _lay = [.. layers]; _id = w is not null ? MonitorOf(w.Hwnd) : d?.Id ?? ""; _obs = obs; _fps = fps; nint a = Open(_id, out _out); if (a == 0 && d is not null && !Fake) throw new IOException("That monitor isn't connected."); int hr = D3D11CreateDevice(a, a == 0 ? 1 : 0, 0, 0x20, 0, 0, 7, out _dev, 0, out _ctx); Rel(ref a); Ck(hr, "graphics card"); (W, H) = SizeOf(d, w, _lay); if (height > 0 && height != H) { W = (int)Math.Round(W * (double)height / H / 2) * 2; H = height; } W &= ~1; H &= ~1;
        nint dx; var g = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); if (((delegate* unmanaged<nint, Guid*, nint*, int>)V(_dev, 0))(_dev, &g, &dx) >= 0) { ((delegate* unmanaged<nint, int, int>)V(dx, 10))(dx, 7); Rel(ref dx); } // ask for a turn ahead of the game, as OBS does
        g = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"); nint mt; if (((delegate* unmanaged<nint, Guid*, nint*, int>)V(_ctx, 0))(_ctx, &g, &mt) >= 0) { ((delegate* unmanaged<nint, int, int>)V(mt, 5))(mt, 1); Rel(ref mt); }
        _y = Tex(W, H, 61, 0, 128, 0); _uv = Tex(W / 2, H / 2, 49, 0, 128, 0); _yView = View(_y, 8); _uvView = View(_uv, 8); for (int i = 0; i < Deep; i++) { _sy[i] = Tex(W, H, 61, 3, 0, 0x20000); _suv[i] = Tex(W / 2, H / 2, 49, 3, 0, 0x20000); }
        PW = Math.Min(960, W) & ~1; PH = (int)Math.Round(PW * (double)H / W / 2) * 2; _p = Tex(PW, PH, 28, 0, 128, 0); _pView = View(_p, 8); for (int i = 0; i < 2; i++) _sp[i] = Tex(PW, PH, 28, 3, 0, 0x20000);
        _cs = Shader("main"); _cs2 = Shader("small"); var b = stackalloc int[6] { Room_ * 4, 0, 4, 0, 0, 0 }; fixed (nint* p = &_cb) Ck(((delegate* unmanaged<nint, int*, nint, nint*, int>)V(_dev, 3))(_dev, b, 0, p), "settings"); if (w is not null) _shot = new(_dev, w.Hwnd, All().Find(x => x.Id == _id) is { Hdr: true }); _white = All().Find(x => x.Id == _id)?.White ?? 80;
    }
    /// <summary>Change what is in front of what, where and whether it shows, without stopping.</summary>
    public void Arrange(IEnumerable<Layer> layers) => _lay = [.. layers];
    /// <summary>How large the picture is before any size is chosen.</summary>
    public static (int w, int h) SizeOf(Display? d, Win.App? w, IReadOnlyList<Layer> l) { if (w is not null) return (w.W, w.H); if (d is not null) return (d.W, d.H); var c = l.FirstOrDefault(x => x.Kind == "camera" && x.Show); if (c is not null && c.DeviceMode.Split('@')[0].Split('x') is [var a, var b] && int.TryParse(a, out int cw) && int.TryParse(b, out int ch) && ch >= 480) return (cw, ch); return (1920, 1080); }

    // ---------------------------------------------------------------- the picture itself
    const string Code = """
        struct Lay { float4 rect, uv; uint4 d; float4 e; }; // d: 0 for the display or which camera, colour mode, how the monitor is turned, whether it is used pixel for pixel. e: half a step for shrinking, brightness
        cbuffer c : register(b0) { uint2 size; uint count; uint arrowOn; float4 arrowAt; uint2 little; uint2 pad; Lay l[8]; };
        Texture2D<float4> src : register(t0); Texture2D<float> y1 : register(t1); Texture2D<float2> c1 : register(t2); Texture2D<float> y2 : register(t3); Texture2D<float2> c2 : register(t4); Texture2D<float> y3 : register(t5); Texture2D<float2> c3 : register(t6); Texture2D<float> y4 : register(t7); Texture2D<float2> c4 : register(t8); Texture2D<float4> arrow : register(t9);
        SamplerState smp : register(s0); RWTexture2D<unorm float> oy : register(u0); RWTexture2D<unorm float2> ouv : register(u1); RWTexture2D<unorm float4> op : register(u2);
        float3 rec709_to_rec2020(float3 v) { return float3(dot(v, float3(0.62740389593469903, 0.32928303837788370, 0.043313065687417225)), dot(v, float3(0.069097289358232075, 0.91954039507545871, 0.011362315566309178)), dot(v, float3(0.016391438875150280, 0.088013307877225749, 0.89559525324762401))); }
        float3 rec2020_to_rec709(float3 v) { return float3(dot(v, float3(1.6604910021084345, -0.58764113878854951, -0.072849863319884883)), dot(v, float3(-0.12455047452159074, 1.1328998971259603, -0.0083494226043694768)), dot(v, float3(-0.018150763354905303, -0.10057889800800739, 1.1187296613629127))); }
        float3 to_linear(float3 u) { return u <= 0.04045 ? u / 12.92 : pow(abs(mad(u, 1. / 1.055, .055 / 1.055)), 2.4); }
        float3 to_srgb(float3 u) { u = saturate(u); return u <= 0.0031308 ? 12.92 * u : 1.055 * pow(u, 1. / 2.4) - 0.055; }
        float3 reinhard(float3 c) { c /= c + 1.; c = saturate(c); c = pow(c, 1. / 2.4); return to_linear(c); }
        float3 shown(Lay a, int2 p, float2 uv)
        {
            uint2 tex; src.GetDimensions(tex.x, tex.y); uint rot = a.d.z; float3 v; if (a.d.w)
            {
                int2 lay = rot == 2 || rot == 4 ? tex.yx : tex, o = p - int2(a.rect.xy) + int2(round(a.uv.xy * lay)), q = o; if (rot == 2) q = int2(o.y, tex.y - 1 - o.x); else if (rot == 3) q = int2(tex) - 1 - o; else if (rot == 4) q = int2(tex.x - 1 - o.y, o.x); v = src.Load(int3(q, 0)).rgb;
            }
            else { uv = rot == 2 ? float2(uv.y, 1 - uv.x) : rot == 3 ? 1 - uv : rot == 4 ? float2(1 - uv.y, uv.x) : uv; v = src.SampleLevel(smp, uv, 0).rgb; }
            if (a.d.y) { v *= a.e.z; if (a.d.y == 1) v = rec2020_to_rec709(reinhard(rec709_to_rec2020(v))); v = round(to_srgb(v) * 255.) / 255.; } // OBS keeps the finished picture in 8 bits before it becomes video
            if (arrowOn) { float2 t = (p + 0.5 - arrowAt.xy) / arrowAt.zw; if (all(t >= 0) && all(t < 1)) { float4 k = arrow.SampleLevel(smp, t, 0); v = k.a == 0 && k.r > 0.5 ? 1 - v : lerp(v, k.rgb, k.a); } }
            return v;
        }
        float3 one(uint i, float2 uv)
        {
            float y; float2 c; if (i == 1) { y = y1.SampleLevel(smp, uv, 0); c = c1.SampleLevel(smp, uv, 0); } else if (i == 2) { y = y2.SampleLevel(smp, uv, 0); c = c2.SampleLevel(smp, uv, 0); } else if (i == 3) { y = y3.SampleLevel(smp, uv, 0); c = c3.SampleLevel(smp, uv, 0); } else { y = y4.SampleLevel(smp, uv, 0); c = c4.SampleLevel(smp, uv, 0); }
            y = (y - 16. / 255.) * (255. / 219.); c = (c - 128. / 255.) * (255. / 224.); return saturate(float3(y + 1.5748 * c.y, y - 0.1873 * c.x - 0.4681 * c.y, y + 1.8556 * c.x));
        }
        float3 rgb(int2 p)
        {
            p = clamp(p, 0, int2(size) - 1); float2 q = p + 0.5; [loop] for (int i = (int)count - 1; i >= 0; i--)
            {
                Lay a = l[i]; if (q.x < a.rect.x || q.y < a.rect.y || q.x >= a.rect.x + a.rect.z || q.y >= a.rect.y + a.rect.w) continue; float2 uv = lerp(a.uv.xy, a.uv.zw, (q - a.rect.xy) / a.rect.zw); if (a.d.x == 0) return shown(a, p, uv); float2 s = a.e.xy;
                return s.x == 0 ? one(a.d.x, uv) : (one(a.d.x, uv + float2(-s.x, -s.y)) + one(a.d.x, uv + float2(s.x, -s.y)) + one(a.d.x, uv + float2(-s.x, s.y)) + one(a.d.x, uv + s)) * 0.25;
            }
            return 0;
        }
        [numthreads(8, 8, 1)] void small(uint3 id : SV_DispatchThreadID)
        {
            if (id.x >= little.x || id.y >= little.y) return; float2 k = (float2)size / little, o = id.xy * k; float3 v = (rgb(int2(o + k * 0.25)) + rgb(int2(o + k * float2(0.75, 0.25))) + rgb(int2(o + k * float2(0.25, 0.75))) + rgb(int2(o + k * 0.75))) * 0.25; op[id.xy] = float4(v.bgr, 1);
        }
        [numthreads(8, 8, 1)] void main(uint3 id : SV_DispatchThreadID)
        {
            int2 o = id.xy * 2; if (o.x >= (int)size.x || o.y >= (int)size.y) return; float3 a = rgb(o), b = rgb(o + int2(1, 0)), c = rgb(o + int2(0, 1)), d = rgb(o + int2(1, 1)), e = rgb(o + int2(-1, 0)), f = rgb(o + int2(-1, 1));
            const float3 ky = float3(0.2126, 0.7152, 0.0722) * (219. / 255.); oy[o] = dot(a, ky) + 16. / 255.; oy[o + int2(1, 0)] = dot(b, ky) + 16. / 255.; oy[o + int2(0, 1)] = dot(c, ky) + 16. / 255.; oy[o + int2(1, 1)] = dot(d, ky) + 16. / 255.;
            float3 m = ((e + a + f + c) * 0.25 + (a + b + c + d) * 0.25) * 0.5; float y = dot(m, float3(0.2126, 0.7152, 0.0722)); ouv[id.xy] = float2((m.b - y) / 1.8556, (m.r - y) / 1.5748) * (224. / 255.) + 128. / 255.;
        }
        """;
    nint Shader(string entry)
    {
        var s = Encoding.ASCII.GetBytes(Code); fixed (byte* p = s) { int hr = D3DCompile(p, s.Length, 0, 0, 0, entry, "cs_5_0", 1 << 15, 0, out nint blob, out nint err); if (hr < 0) throw new IOException("colour step: " + (err != 0 ? Marshal.PtrToStringAnsi(((delegate* unmanaged<nint, nint>)V(err, 3))(err)) : hr.ToString("X8"))); if (err != 0) Rel(ref err);
            nint code = ((delegate* unmanaged<nint, nint>)V(blob, 3))(blob), n = ((delegate* unmanaged<nint, nint>)V(blob, 4))(blob); nint cs; hr = ((delegate* unmanaged<nint, nint, nint, nint, nint*, int>)V(_dev, 18))(_dev, code, n, 0, &cs); Rel(ref blob); Ck(hr, "colour step");
            var sd = stackalloc int[13]; sd[0] = 0x14; sd[1] = sd[2] = sd[3] = 3; sd[5] = 1; sd[6] = 1; ((float*)sd)[12] = float.MaxValue; nint sm; if (((delegate* unmanaged<nint, int*, nint*, int>)V(_dev, 23))(_dev, sd, &sm) >= 0) { ((delegate* unmanaged<nint, int, int, nint*, void>)V(_ctx, 70))(_ctx, 0, 1, &sm); Rel(ref sm); } return cs; }
    }
    /// <summary>Copy in a picture of the given kind, making room for it when the size or kind changed.</summary>
    void Room(int w, int h, uint fmt) { if (_src != 0 && w == _tw && h == _th && fmt == _fmt) return; Rel(ref _srcView); Rel(ref _src); _tw = w; _th = h; _fmt = fmt; _src = Tex(w, h, (int)fmt, 0, 8, 0); _srcView = View(_src, 7); }
    const int Room_ = 12 + 8 * 16; readonly nint[] _views = new nint[10]; sealed class Up { public nint Y, UV, Yv, UVv; public int W, H; public long Seen; } readonly Dictionary<Cam, Up> _ups = [];
    /// <summary>Work out what goes where, and bring in new pictures from the cameras.</summary>
    void Set()
    {
        var c = stackalloc int[Room_]; new Span<int>(c, Room_).Clear(); var f = (float*)c; c[0] = W; c[1] = H; c[8] = PW; c[9] = PH; int n = 0, cams = 0; for (int i = 0; i < 10; i++) _views[i] = 0; _views[0] = _srcView; var used = new HashSet<Cam>();
        foreach (var l in _lay)
        {
            if (!l.Show || n == 8) continue; int o = 12 + n * 16; double sw, sh, cu = 0, cv = 0, cw = 1, chh = 1; if (l.Kind == "display")
            {
                if (_src == 0) continue; sw = _rot is 2 or 4 ? _th : _tw; sh = _rot is 2 or 4 ? _tw : _th; if (_shot is not null) { var (x0, y0, w0, h0) = _shot.Inside; cu = x0 / sw; cv = y0 / sh; cw = Math.Min(1, w0 / sw); chh = Math.Min(1, h0 / sh); sw = Math.Min(w0, sw); sh = Math.Min(h0, sh); }
                bool hdr = _fmt == 10; c[o + 8] = 0; c[o + 9] = !hdr ? 0 : _obs ? 1 : 2; c[o + 10] = _rot; f[o + 14] = (float)(80 / (_obs ? ObsWhite : _white));
            }
            else
            {
                if (cams == 4 || Cams.Get(l) is not { Live: true } cam) continue; if (!_ups.TryGetValue(cam, out var u)) _ups[cam] = u = new(); used.Add(cam); cam.Newest(ref u.Seen, (p, w, h) =>
                {
                    if (u.W != w || u.H != h) { Rel(ref u.Yv); Rel(ref u.UVv); Rel(ref u.Y); Rel(ref u.UV); u.W = w; u.H = h; u.Y = Tex(w, h, 61, 0, 8, 0); u.UV = Tex(w / 2, h / 2, 49, 0, 8, 0); u.Yv = View(u.Y, 7); u.UVv = View(u.UV, 7); } Put(u.Y, (void*)p, w); Put(u.UV, (byte*)p + w * h, w);
                }); if (u.Y == 0) continue; cams++; c[o + 8] = cams; _views[cams * 2 - 1] = u.Yv; _views[cams * 2] = u.UVv; sw = u.W; sh = u.H;
            }
            var (x, y, pw, ph, u0, v0, u1, v1) = l.Place(sw, sh, W, H); f[o] = (float)x; f[o + 1] = (float)y; f[o + 2] = (float)pw; f[o + 3] = (float)ph; f[o + 4] = (float)(cu + u0 * cw); f[o + 5] = (float)(cv + v0 * chh); f[o + 6] = (float)(cu + u1 * cw); f[o + 7] = (float)(cv + v1 * chh);
            if (l.Kind == "display") { c[o + 11] = Math.Abs((u1 - u0) * sw - pw) < 0.5 && Math.Abs((v1 - v0) * sh - ph) < 0.5 ? 1 : 0; if (l.Pointer && _shot is null && _arrowView != 0 && _arrowShown) { double kx = pw / ((u1 - u0) * sw), ky = ph / ((v1 - v0) * sh); c[3] = 1; f[4] = (float)(x + (_ax - u0 * sw) * kx); f[5] = (float)(y + (_ay - v0 * sh) * ky); f[6] = (float)(_aw * kx); f[7] = (float)(_ah * ky); _views[9] = _arrowView; } if (_shot is not null) _shot.Pointer(l.Pointer); }
            else if ((u1 - u0) * sw > pw * 1.2) { f[o + 12] = (float)((u1 - u0) / pw / 4); f[o + 13] = (float)((v1 - v0) / ph / 4); }
            n++;
        }
        c[2] = n; Put(_cb, c, 0); foreach (var k in _ups.Keys.Where(k => !used.Contains(k)).ToList()) { var u = _ups[k]; Rel(ref u.Yv); Rel(ref u.UVv); Rel(ref u.Y); Rel(ref u.UV); _ups.Remove(k); }
    }
    void Put(nint to, void* from, int row) => ((delegate* unmanaged<nint, nint, int, nint, void*, int, int, void>)V(_ctx, 48))(_ctx, to, 0, 0, from, row, 0);
    void Go(nint shader, int x, int y)
    {
        nint cb = _cb; var uv = stackalloc nint[3] { _yView, _uvView, _pView }; ((delegate* unmanaged<nint, nint, nint, int, void>)V(_ctx, 69))(_ctx, shader, 0, 0); ((delegate* unmanaged<nint, int, int, nint*, void>)V(_ctx, 71))(_ctx, 0, 1, &cb); fixed (nint* v = _views) ((delegate* unmanaged<nint, int, int, nint*, void>)V(_ctx, 67))(_ctx, 0, 10, v); ((delegate* unmanaged<nint, int, int, nint*, nint, void>)V(_ctx, 68))(_ctx, 0, 3, uv, 0);
        ((delegate* unmanaged<nint, int, int, int, void>)V(_ctx, 41))(_ctx, x, y, 1); var zero = stackalloc nint[10]; for (int i = 0; i < 10; i++) zero[i] = 0; ((delegate* unmanaged<nint, int, int, nint*, void>)V(_ctx, 67))(_ctx, 0, 10, zero); ((delegate* unmanaged<nint, int, int, nint*, nint, void>)V(_ctx, 68))(_ctx, 0, 3, zero, 0);
    }
    void Flush() => ((delegate* unmanaged<nint, void>)V(_ctx, 111))(_ctx);
    void Convert(int slot) { Go(_cs, (W / 2 + 7) / 8, (H / 2 + 7) / 8); Copy(_sy[slot], _y); Copy(_suv[slot], _uv); Flush(); }
    long _pn, _pdue; byte[] _pb = [];
    /// <summary>The small picture for the Capture tab, at most 30 times a second and never waited for.</summary>
    void Small()
    {
        if (!Watched || Seen is null) return; if (_pn > 0) { nint t = _sp[(_pn - 1) % 2]; Mapped m; int hr = ((delegate* unmanaged<nint, nint, int, int, int, Mapped*, int>)V(_ctx, 14))(_ctx, t, 0, 1, 0x100000, &m); if (hr >= 0) { if (_pb.Length != PW * PH * 4) _pb = new byte[PW * PH * 4]; for (int i = 0; i < PH; i++) new ReadOnlySpan<byte>((byte*)m.Data + (long)i * m.Row, PW * 4).CopyTo(_pb.AsSpan(i * PW * 4)); ((delegate* unmanaged<nint, nint, int, void>)V(_ctx, 15))(_ctx, t, 0); _pn = 0; Seen(_pb, PW, PH); } else if (hr != unchecked((int)0x887A000A)) _pn = 0; }
        if (_pn == 0 && Win.Now >= _pdue) { _pdue = Win.Now + 300_000; Go(_cs2, (PW + 7) / 8, (PH + 7) / 8); Copy(_sp[0], _p); Flush(); _pn = 1; }
    }
    void Copy(nint to, nint from) => ((delegate* unmanaged<nint, nint, nint, void>)V(_ctx, 47))(_ctx, to, from);
    /// <summary>Bring one finished picture into memory. False while the card is still working on it and there is time to wait.</summary>
    bool Fetch(int slot, byte[] to, bool wait)
    {
        for (int k = 0; k < 2; k++)
        {
            nint t = k == 0 ? _sy[slot] : _suv[slot]; Mapped m; int hr = ((delegate* unmanaged<nint, nint, int, int, int, Mapped*, int>)V(_ctx, 14))(_ctx, t, 0, 1, wait ? 0 : 0x100000, &m); if (hr == unchecked((int)0x887A000A)) return false; Ck(hr, "picture"); int rows = k == 0 ? H : H / 2, at = k == 0 ? 0 : W * H;
            for (int i = 0; i < rows; i++) new ReadOnlySpan<byte>((byte*)m.Data + (long)i * m.Row, W).CopyTo(to.AsSpan(at + i * W)); ((delegate* unmanaged<nint, nint, int, void>)V(_ctx, 15))(_ctx, t, 0);
        }
        return true;
    }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public nint Data; public int Row, Depth; }

    // ---------------------------------------------------------------- taking pictures from Windows
    void Duplicate()
    {
        var g = new Guid("80A07424-AB52-42EB-833C-0C42FD282D98"); nint o5; int hr = ((delegate* unmanaged<nint, Guid*, nint*, int>)V(_out, 0))(_out, &g, &o5); Ck(hr, "this needs a newer Windows"); var me = All().Find(x => x.Id == _id); bool hdr = me?.Hdr == true; _white = me?.White ?? 80; var f = stackalloc int[1] { hdr ? 10 : 87 }; /* the format the monitor really uses, so nothing is rounded on the way */ nint d; hr = ((delegate* unmanaged<nint, nint, int, int, int*, nint*, int>)V(o5, 26))(o5, _dev, 0, 1, f, &d); Rel(ref o5);
        if (hr == unchecked((int)0x887A0022)) throw new IOException("Too many programs are recording that monitor already."); Ck(hr, "Windows refused to share that monitor"); _dup = d; var ds = stackalloc int[10]; ((delegate* unmanaged<nint, int*, void>)V(d, 7))(d, ds); _rot = ds[7];
    }
    /// <summary>Only ask whether it would work. No picture is taken.</summary>
    public string Ask() { Duplicate(); var ds = stackalloc int[10]; ((delegate* unmanaged<nint, int*, void>)V(_dup, 7))(_dup, ds); Rel(ref _dup); return $"{ds[0]}x{ds[1]} format {ds[4]} turned {_rot}"; }
    long _last; bool _any;
    /// <summary>Take the newest picture of the monitor, if it changed.</summary>
    bool Grab()
    {
        if (Fake) { Pretend(); return true; }
        if (_shot is not null) { if (_shot.Next() is not { t: not 0 } s) return false; try { Room(s.w, s.h, s.fmt); Copy(_src, s.t); _rot = 1; return true; } finally { Rel(ref s.t); _shot.Done(); } } if (_out == 0) return false;
        if (_dup == 0) { try { Duplicate(); Problem = ""; } catch (Exception e) { Problem = e.Message; return false; } } var info = stackalloc long[6]; nint res = 0; int hr = ((delegate* unmanaged<nint, int, long*, nint*, int>)V(_dup, 8))(_dup, 0, info, &res); if (hr == unchecked((int)0x887A0027)) return false; if (hr < 0) { Rel(ref _dup); return false; } // the screen mode changed: start over at the next picture
        if (info[1] != 0) Arrow((int*)info);
        bool got = false; try { if (info[0] != 0 || !_any) { var g = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); nint t; Ck(((delegate* unmanaged<nint, Guid*, nint*, int>)V(res, 0))(res, &g, &t), "picture"); var d = stackalloc int[11]; ((delegate* unmanaged<nint, int*, void>)V(t, 10))(t, d); Room(d[0], d[1], (uint)d[4]); Copy(_src, t); Rel(ref t); got = true; long at = (long)((Int128)info[0] * 10_000_000 / System.Diagnostics.Stopwatch.Frequency); if (_last > 0 && at - _last > 300_000) { Gaps++; LongestGapMs = Math.Max(LongestGapMs, (at - _last) / 1e4); } _last = at; } }
        finally { Rel(ref res); ((delegate* unmanaged<nint, int>)V(_dup, 14))(_dup); } return got;
    }

    // The pointer comes apart from the picture, so it can be left out.
    nint _arrow, _arrowView; bool _arrowShown; int _ax, _ay, _aw, _ah;
    void Arrow(int* i)
    {
        _arrowShown = i[8] != 0; if (_arrowShown) { _ax = i[6]; _ay = i[7]; } int n = i[10]; if (n <= 0) return; var b = new byte[n]; var s = stackalloc int[6]; int need; fixed (byte* p = b) if (((delegate* unmanaged<nint, int, byte*, int*, int*, int>)V(_dup, 11))(_dup, n, p, &need, s) < 0) return; Shape(b, s[0], s[1], s[2], s[3]);
    }
    /// <summary>Windows has three kinds of pointer. All become one picture, where see-through white means "turn what is behind it inside out", as the text pointer does.</summary>
    void Shape(byte[] b, int type, int w, int h, int pitch)
    {
        if (type == 1) h /= 2; if (w <= 0 || h <= 0) return; var px = new uint[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            if (type == 1) { bool and = (b[y * pitch + x / 8] >> (7 - x % 8) & 1) != 0, xor = (b[(y + h) * pitch + x / 8] >> (7 - x % 8) & 1) != 0; px[y * w + x] = and ? xor ? 0xFFFFFFu : 0 : xor ? 0xFFFFFFFF : 0xFF000000; }
            else { uint v = BitConverter.ToUInt32(b, y * pitch + x * 4); px[y * w + x] = type == 2 ? v : v >> 24 == 0 ? v | 0xFF000000 : (v & 0xFFFFFF) == 0 ? 0u : 0xFFFFFFu; }
        }
        Rel(ref _arrowView); Rel(ref _arrow); _aw = w; _ah = h; _arrow = Tex(w, h, 87, 0, 8, 0); fixed (uint* p = px) Put(_arrow, p, w * 4); _arrowView = View(_arrow, 7);
    }

    /// <summary>For checks: a made-up moving HDR picture with a clock in it takes the place of the monitor, and nothing on the screen is read.</summary>
    public static bool Fake = Cam.Testing; nint _big, _lit, _dark; int _turn;
    static readonly string? _film = Environment.GetEnvironmentVariable("SNAPBACK_FILM"); byte[]? _still; bool _reel;
    void Pretend()
    {
        if (_film is not null) { if (!_reel) { _reel = true; new Thread(() => { try { using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Engine.Ff, $"-v error -re -stream_loop -1 -i \"{_film}\" -an -vf scale={W}:{H} -pix_fmt bgra -f rawvideo -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!; while (!_stop) { var b = new byte[W * H * 4]; p.StandardOutput.BaseStream.ReadExactly(b); _still = b; } p.Kill(); } catch { } }) { IsBackground = true }.Start(); } if (_still is { } s) { Room(W, H, 87); _rot = 1; fixed (byte* q = s) Put(_src, q, W * 4); } return; }
        int bw = W + 1024; if (_big == 0) { var r = new Random(5); ushort H2(double v) => BitConverter.HalfToUInt16Bits((Half)v); nint Fill(int w, int h, Func<int, int, double> v) { nint t = Tex(w, h, 10, 0, 8, 0); var px = new ushort[w * h * 4]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { double c = v(x, y); int i = (y * w + x) * 4; px[i] = H2(c); px[i + 1] = H2(c * .8); px[i + 2] = H2(c * .5 + .3); px[i + 3] = H2(1); } fixed (ushort* p = px) ((delegate* unmanaged<nint, nint, int, nint, void*, int, int, void>)V(_ctx, 48))(_ctx, t, 0, 0, p, w * 8, 0); return t; } _big = Fill(bw, H, (x, y) => 1.2 + .8 * Math.Sin((x % 1024) * Math.PI / 128 + y / 90.0) * Math.Cos(y / 37.0) + r.NextDouble() * .15); _lit = Fill(48, 48, (_, _) => 6); _dark = Fill(48, 48, (_, _) => 0); Room(W, H, 10); }
        long ms = Win.Now / 10_000 % 16_000_000; void At(nint t, int x, int y, int sx, int w, int h) { var b = stackalloc int[6] { sx, 0, 0, sx + w, h, 1 }; ((delegate* unmanaged<nint, nint, int, int, int, int, nint, int, int*, void>)V(_ctx, 46))(_ctx, _src, 0, x, y, 0, t, 0, b); } At(_big, 0, 0, (int)(ms / 4 % 1024), W, H); _rot = 1; if (_arrow == 0) { var k = new byte[32 * 32 * 4]; for (int y = 0; y < 20; y++) for (int x = 0; x <= y * 2 / 3; x++) { int j = (y * 32 + x) * 4; byte v = (byte)(x == 0 || x >= y * 2 / 3 || y == 19 ? 0 : 255); k[j] = k[j + 1] = k[j + 2] = v; k[j + 3] = 255; } Shape(k, 2, 32, 32, 128); } _arrowShown = true; _ax = (int)(ms / 5 % W); _ay = H / 2; for (int i = 0; i < 24; i++) At((ms >> i & 1) == 1 ? _lit : _dark, i * 48, 0, 0, 48, 48); _turn++;
    }

    /// <summary>One picture every 1/60 second, on the clock, until it is stopped. The newest one is always used, as OBS does.</summary>
    public void Run(Stream? to, Func<int, (ushort[] px, int w, int h)?>? pattern = null)
    {
        nint timer = CreateWaitableTimerExW(0, 0, 2, 0x1F0003); var free = new System.Collections.Concurrent.BlockingCollection<byte[]>(); var full = new System.Collections.Concurrent.BlockingCollection<byte[]>(); if (to is not null) for (int i = 0; i < 6; i++) free.Add(new byte[W * H * 3 / 2]); var write = new Thread(() => { try { foreach (var b in full.GetConsumingEnumerable()) { to!.Write(b); free.Add(b); } } catch { _stop = true; } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; write.Start();
        try
        {
            // Wait for the first picture, so the clip never starts black.
            bool main = pattern is null && to is not null && _lay.Any(l => l.Kind == "display" && l.Show); if (main) for (int i = 0; i < 400 && !_stop && !_any; i++) { _any = Grab(); if (!_any) Thread.Sleep(5); } if (main && !_any) { if (Problem == "") Problem = _shot is null ? "No picture arrived from that monitor." : "No picture arrived from that window."; return; }
            long t0 = Win.Now, n = 0, sent = 0; T0 = t0; bool any = true; byte[]? last = null; while (!_stop)
            {
                long due = t0 + n * 10_000_000 / _fps, left = due - Win.Now; if (left > 0) { long rel = -left; SetWaitableTimer(timer, &rel, 0, 0, 0, 0); WaitForSingleObject(timer, 100); }
                else if (left < -2_000_000) Late++;
                if (pattern is not null) { if (pattern((int)n) is not { } p) break; Room(p.w, p.h, 10); fixed (ushort* d = p.px) ((delegate* unmanaged<nint, nint, int, nint, void*, int, int, void>)V(_ctx, 48))(_ctx, _src, 0, 0, d, p.w * 8, 0); any = true; } else any = Grab(); if (any) _any = true; else Repeats++; if (_shot is { Gone: true }) { Problem = "The window was closed."; break; } Set(); Small(); if (to is null) { Frames = ++n; continue; }
                // Two pictures are always on their way through the card, so the program never stands still waiting for it.
                Convert((int)(n % Deep)); n++; Frames = n; if (n - sent > 2) { var b = free.Take(); if (Fetch((int)(sent % Deep), b, n - sent >= Deep - 1)) { full.Add(last = b); sent++; while (n - sent > 2) { b = free.Take(); if (!Fetch((int)(sent % Deep), b, n - sent >= Deep - 1)) { free.Add(b); break; } full.Add(b); sent++; } } else free.Add(b); }
            }
            if (pattern is not null) while (sent < n) { var b = free.Take(); Fetch((int)(sent++ % Deep), b, true); full.Add(b); }
        }
        catch (Exception e) { Problem = e.Message; }
        finally { full.CompleteAdding(); write.Join(3000); CloseHandle(timer); try { to?.Dispose(); } catch { } }
    }
    public void Stop() => _stop = true;
    public void Dispose() { _stop = true; _shot?.Dispose(); foreach (var u in _ups.Values) { Rel(ref u.Yv); Rel(ref u.UVv); Rel(ref u.Y); Rel(ref u.UV); } _ups.Clear(); Rel(ref _arrowView); Rel(ref _arrow); Rel(ref _big); Rel(ref _lit); Rel(ref _dark); Rel(ref _pView); Rel(ref _p); Rel(ref _sp[0]); Rel(ref _sp[1]); Rel(ref _cs2); Rel(ref _dup); Rel(ref _srcView); Rel(ref _src); Rel(ref _yView); Rel(ref _uvView); Rel(ref _y); Rel(ref _uv); for (int i = 0; i < Deep; i++) { Rel(ref _sy[i]); Rel(ref _suv[i]); } Rel(ref _cs); Rel(ref _cb); Rel(ref _out); Rel(ref _ctx); Rel(ref _dev); }

    // ---------------------------------------------------------------- which monitors there are
    public static List<Display> All()
    {
        var l = new List<Display>(); var nice = Whites(); foreach (var (id, x, y, w, h, cs, a, o) in Outputs()) { nint p = a, q = o; Rel(ref p); Rel(ref q); nice.TryGetValue(id, out var n); l.Add(new(id, n.name is { Length: > 0 } s ? s : id.Replace(@"\\.\", ""), w, h, x == 0 && y == 0, cs == 12, n.white > 0 ? n.white : 80)); } return [.. l.OrderByDescending(d => d.Primary)];
    }
    public static string MonitorOf(nint hwnd) { var m = stackalloc byte[104]; *(int*)m = 104; return GetMonitorInfoW(MonitorFromWindow(hwnd, 2), m) ? new((char*)(m + 40)) : ""; } [DllImport("user32")] static extern nint MonitorFromWindow(nint h, int f); [DllImport("user32")] static extern bool GetMonitorInfoW(nint m, byte* i);
    static nint Open(string id, out nint output) { nint found = 0; output = 0; foreach (var x in Outputs()) { nint p = x.a, q = x.o; if (x.id == id && found == 0) { found = p; output = q; } else { Rel(ref p); Rel(ref q); } } return found; }
    static List<(string id, int x, int y, int w, int h, int cs, nint a, nint o)> Outputs()
    {
        var l = new List<(string, int, int, int, int, int, nint, nint)>(); var fg = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); if (CreateDXGIFactory1(&fg, out nint f) < 0) return l; for (uint i = 0; ; i++)
        {
            nint a; if (((delegate* unmanaged<nint, uint, nint*, int>)V(f, 12))(f, i, &a) != 0) break; for (uint j = 0; ; j++)
            {
                nint o; if (((delegate* unmanaged<nint, uint, nint*, int>)V(a, 7))(a, j, &o) != 0) break; var g = new Guid("068346e8-aaec-4b84-add7-137f513f77a1"); nint o6; var e = stackalloc byte[300]; if (((delegate* unmanaged<nint, Guid*, nint*, int>)V(o, 0))(o, &g, &o6) < 0) { Rel(ref o); continue; } ((delegate* unmanaged<nint, byte*, int>)V(o6, 27))(o6, e); Rel(ref o6); int* r = (int*)(e + 64); ((delegate* unmanaged<nint, int>)V(a, 1))(a); l.Add((new string((char*)e), r[0], r[1], r[2] - r[0], r[3] - r[1], r[9], a, o));
            }
            Rel(ref a);
        }
        Rel(ref f); return l;
    }
    /// <summary>Each monitor's name and how bright Windows shows normal white on it.</summary>
    static Dictionary<string, (string name, double white)> Whites()
    {
        var l = new Dictionary<string, (string, double)>(); int np, nm; if (GetDisplayConfigBufferSizes(2, &np, &nm) != 0) return l; var p = new byte[np * 72]; var m = new byte[nm * 64]; fixed (byte* pp = p, mp = m)
        {
            if (QueryDisplayConfig(2, &np, pp, &nm, mp, 0) != 0) return l; for (int i = 0; i < np; i++)
            {
                byte* q = pp + i * 72; var s = stackalloc byte[84]; int* si = (int*)s; si[0] = 1; si[1] = 84; *(long*)(s + 8) = *(long*)q; si[4] = *(int*)(q + 8); if (DisplayConfigGetDeviceInfo(s) != 0) continue; string id = new((char*)(s + 20)); var t = stackalloc byte[420]; int* ti = (int*)t; ti[0] = 2; ti[1] = 420; *(long*)(t + 8) = *(long*)(q + 20); ti[4] = *(int*)(q + 28); string name = DisplayConfigGetDeviceInfo(t) == 0 ? new((char*)(t + 36)) : "";
                var w = stackalloc int[6]; w[0] = 11; w[1] = 24; *(long*)(w + 2) = *(long*)(q + 20); w[4] = *(int*)(q + 28); l[id] = (name, DisplayConfigGetDeviceInfo((byte*)w) == 0 ? w[5] * 80 / 1000.0 : 0);
            }
        }
        return l;
    }

    nint Tex(int w, int h, int fmt, int usage, int bind, int cpu) { var d = stackalloc int[11] { w, h, 1, 1, fmt, 1, 0, usage, bind, cpu, 0 }; nint t; Ck(((delegate* unmanaged<nint, int*, nint, nint*, int>)V(_dev, 5))(_dev, d, 0, &t), "memory on the graphics card"); return t; }
    nint View(nint t, int slot) { nint v; Ck(((delegate* unmanaged<nint, nint, nint, nint*, int>)V(_dev, slot))(_dev, t, 0, &v), "view"); return v; }
    internal static nint V(nint o, int i) => (*(nint**)o)[i]; internal static void Rel(ref nint o) { if (o != 0) { ((delegate* unmanaged<nint, int>)V(o, 2))(o); o = 0; } }
    internal static void Ck(int hr, string what) { if (hr < 0) throw new IOException($"Couldn't record the monitor: {what} (0x{hr:X8})."); }
    [DllImport("d3d11")] static extern int D3D11CreateDevice(nint a, int type, nint sw, int fl, nint lv, int n, int sdk, out nint dev, nint got, out nint ctx); [DllImport("dxgi")] static extern int CreateDXGIFactory1(Guid* g, out nint f);
    [DllImport("d3dcompiler_47")] static extern int D3DCompile(byte* s, nint n, nint name, nint def, nint inc, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, int f1, int f2, out nint code, out nint err);
    [DllImport("kernel32")] static extern nint CreateWaitableTimerExW(nint a, nint n, int f, int acc); [DllImport("kernel32")] static extern bool SetWaitableTimer(nint t, long* due, int p, nint c, nint x, int r); [DllImport("kernel32")] static extern int WaitForSingleObject(nint h, int ms); [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(int f, int* p, int* m); [DllImport("user32")] static extern int QueryDisplayConfig(int f, int* np, byte* p, int* nm, byte* m, nint t); [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(byte* p);
}


/// <summary>One window, through Windows' own window capture, so what lies in front of it stays out of the picture.</summary>
sealed unsafe class Shot : IDisposable
{
    nint _wdev, _pool, _ses, _frame, _item; readonly nint _hwnd; readonly int _fmt; int _w, _h; bool? _ptr; public bool Gone => !Win.IsWindow(_hwnd);
    public Shot(nint dev, nint hwnd, bool hdr)
    {
        _hwnd = hwnd; _fmt = hdr ? 10 : 87; RoInitialize(1); var g = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); nint dx; Board.Ck(Q(dev, g, &dx), "window"); nint wd; int hr = CreateDirect3D11DeviceFromDXGIDevice(dx, &wd); Board.Rel(ref dx); Board.Ck(hr, "window"); _wdev = wd;
        nint f = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", "3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), it; g = new("79C3F95B-31F7-4EC2-A464-632EF5D30760"); hr = ((delegate* unmanaged<nint, nint, Guid*, nint*, int>)Board.V(f, 3))(f, hwnd, &g, &it); Board.Rel(ref f); Board.Ck(hr, "Windows refused to share that window"); _item = it; long z; Board.Ck(((delegate* unmanaged<nint, long*, int>)Board.V(it, 7))(it, &z), "window"); (_w, _h) = ((int)z, (int)(z >> 32));
        f = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", "589B103F-6BBC-5DF5-A991-02E28B3B66D5"); nint p; hr = ((delegate* unmanaged<nint, nint, int, int, long, nint*, int>)Board.V(f, 6))(f, _wdev, _fmt, 2, z, &p); Board.Rel(ref f); Board.Ck(hr, "window"); _pool = p; nint s; Board.Ck(((delegate* unmanaged<nint, nint, nint*, int>)Board.V(p, 10))(p, it, &s), "window"); _ses = s;
        Say("F2CDD966-22AE-5EA1-9596-3A289344C3BE", 7, 0); /* no yellow border, where Windows allows that */ g = new("67C0EA62-1F85-5061-925A-239BE0AC09CB"); nint q; if (Q(s, g, &q) >= 0) { ((delegate* unmanaged<nint, long, int>)Board.V(q, 7))(q, 10_000); Board.Rel(ref q); } Board.Ck(((delegate* unmanaged<nint, int>)Board.V(s, 6))(s), "window");
    }
    void Say(string id, int slot, byte v) { nint q; if (Q(_ses, new(id), &q) >= 0) { ((delegate* unmanaged<nint, byte, int>)Board.V(q, slot))(q, v); Board.Rel(ref q); } }
    public void Pointer(bool on) { if (_ptr == on) return; _ptr = on; Say("2C39AE40-7D2E-5044-804E-8B6799D4CF9E", 7, (byte)(on ? 1 : 0)); }
    /// <summary>The newest picture of the window, or nothing when it hasn't changed.</summary>
    public (nint t, int w, int h, uint fmt)? Next()
    {
        nint f = 0; while (true) { nint n; if (((delegate* unmanaged<nint, nint*, int>)Board.V(_pool, 7))(_pool, &n) < 0 || n == 0) break; if (f != 0) Close(ref f); f = n; } if (f == 0) return null; _frame = f; long z; ((delegate* unmanaged<nint, long*, int>)Board.V(f, 8))(f, &z); int w = (int)z, h = (int)(z >> 32);
        if ((w != _w || h != _h) && w > 0 && h > 0) { (_w, _h) = (w, h); Close(ref _frame); ((delegate* unmanaged<nint, nint, int, int, long, int>)Board.V(_pool, 6))(_pool, _wdev, _fmt, 2, z); return null; }
        nint s, a, t; if (((delegate* unmanaged<nint, nint*, int>)Board.V(f, 6))(f, &s) < 0) { Done(); return null; } int hr = Q(s, new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), &a); Board.Rel(ref s); if (hr < 0) { Done(); return null; } var g = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); hr = ((delegate* unmanaged<nint, Guid*, nint*, int>)Board.V(a, 3))(a, &g, &t); Board.Rel(ref a); if (hr < 0) { Done(); return null; } var d = stackalloc int[11]; ((delegate* unmanaged<nint, int*, void>)Board.V(t, 10))(t, d); return (t, d[0], d[1], (uint)d[4]);
    }
    public void Done() => Close(ref _frame);
    /// <summary>The part without the title bar and edges.</summary>
    public (double x, double y, double w, double h) Inside { get { var r = stackalloc int[4]; var c = stackalloc int[4]; var p = stackalloc int[2] { 0, 0 }; if (DwmGetWindowAttribute(_hwnd, 9, r, 16) != 0 || !GetClientRect(_hwnd, c) || !ClientToScreen(_hwnd, p) || c[2] < 2 || c[3] < 2) return (0, 0, _w, _h); double x = Math.Clamp(p[0] - r[0], 0, _w), y = Math.Clamp(p[1] - r[1], 0, _h); return (x, y, Math.Min(c[2], _w - x), Math.Min(c[3], _h - y)); } }
    static int Q(nint o, Guid g, nint* to) => ((delegate* unmanaged<nint, Guid*, nint*, int>)Board.V(o, 0))(o, &g, to);
    static void Close(ref nint o) { if (o == 0) return; nint c; if (Q(o, new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E"), &c) >= 0) { ((delegate* unmanaged<nint, int>)Board.V(c, 6))(c); Board.Rel(ref c); } Board.Rel(ref o); }
    static nint Factory(string name, string iid) { nint s, f; WindowsCreateString(name, name.Length, &s); var g = new Guid(iid); int hr = RoGetActivationFactory(s, &g, &f); WindowsDeleteString(s); Board.Ck(hr, "this needs a newer Windows"); return f; }
    public void Dispose() { Close(ref _frame); Close(ref _ses); Close(ref _pool); Board.Rel(ref _item); Board.Rel(ref _wdev); }
    [DllImport("d3d11")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint d, nint* o); [DllImport("combase")] static extern int RoInitialize(int t); [DllImport("combase")] static extern int RoGetActivationFactory(nint s, Guid* g, nint* o); [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int n, nint* o); [DllImport("combase")] static extern int WindowsDeleteString(nint s);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int a, int* v, int n); [DllImport("user32")] static extern bool GetClientRect(nint h, int* r); [DllImport("user32")] static extern bool ClientToScreen(nint h, int* p);
}
