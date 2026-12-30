using System.Runtime.InteropServices;
using System.Text;

namespace Snapback;

/// <summary>The few OpenGL calls the compositor needs, plus creating a context on a window.</summary>
public static unsafe class Gl
{
    [DllImport("opengl32", CharSet = CharSet.Ansi)] static extern IntPtr wglGetProcAddress(string n);
    [DllImport("opengl32")] static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32")] static extern bool wglMakeCurrent(IntPtr dc, IntPtr rc);
    [DllImport("opengl32")] static extern bool wglDeleteContext(IntPtr rc);
    [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr m, string n);
    [DllImport("gdi32")] static extern int ChoosePixelFormat(IntPtr dc, ref PFD p);
    [DllImport("gdi32")] static extern bool SetPixelFormat(IntPtr dc, int f, ref PFD p);
    [DllImport("gdi32")] public static extern bool SwapBuffers(IntPtr dc);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct PFD { public short size, ver; public int flags; public byte type, color, r, rs, g, gs, b, bs, a, as_, acc, ar, ag, ab, aa, depth, stencil, aux, layer, res; public int lm, vm, dm; }
    static readonly IntPtr Lib = NativeLibrary.Load("opengl32.dll");
    public static IntPtr Proc(string n) { var p = wglGetProcAddress(n); long v = p.ToInt64(); return v is 0 or 1 or 2 or 3 or -1 ? GetProcAddress(Lib, n) : p; }

    public sealed class Context : IDisposable
    {
        public readonly IntPtr Dc; readonly IntPtr _rc, _wnd; readonly bool _own;
        /// <summary>Make a context on a window, or on a hidden one of its own. It belongs to the calling thread.</summary>
        public Context(IntPtr wnd)
        {
            if (wnd == 0) { wnd = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 16, 16, 0, 0, 0, 0); _own = true; }
            _wnd = wnd; Dc = GetDC(wnd); var p = new PFD { size = (short)sizeof(PFD), ver = 1, flags = 4 | 0x20 | 1, color = 32, a = 8 }; int f = ChoosePixelFormat(Dc, ref p); if (f == 0 || !SetPixelFormat(Dc, f, ref p)) throw new InvalidOperationException("The graphics card would not open a preview surface.");
            var tmp = wglCreateContext(Dc); wglMakeCurrent(Dc, tmp); var cc = (delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr>)wglGetProcAddress("wglCreateContextAttribsARB");
            if (cc != null) { int* at = stackalloc int[] { 0x2091, 3, 0x2092, 3, 0x9126, 1, 0 }; _rc = cc(Dc, 0, at); }
            if (_rc == 0) _rc = tmp; else { wglMakeCurrent(Dc, _rc); wglDeleteContext(tmp); }
            Load(); var si = (delegate* unmanaged<int, int>)wglGetProcAddress("wglSwapIntervalEXT"); if (si != null) si(1);
        }
        public void Dispose() { wglMakeCurrent(0, 0); wglDeleteContext(_rc); ReleaseDC(_wnd, Dc); if (_own) DestroyWindow(_wnd); }
    }

    static delegate* unmanaged<int, uint*, void> _genTex, _delTex, _genFbo, _delFbo, _genVao, _genBuf, _delBuf; static delegate* unmanaged<int, uint, void> _bindTex, _bindFbo, _bindBuf;
    static delegate* unmanaged<int, int, int, int, int, int, int, int, void*, void> _texImg; static delegate* unmanaged<int, int, int, int, int, int, int, int, void*, void> _texSub; static delegate* unmanaged<int, int, int, void> _texPar; static delegate* unmanaged<int, void> _active, _enable, _disable, _genMip, _readBuf;
    static delegate* unmanaged<int, int, int, uint, int, void> _fboTex; static delegate* unmanaged<int, int> _fboStat; static delegate* unmanaged<int, int, int, int, void> _viewport; static delegate* unmanaged<float, float, float, float, void> _clearCol; static delegate* unmanaged<int, void> _clear; static delegate* unmanaged<int, int, int, void> _draw;
    static delegate* unmanaged<int, uint> _mkShader; static delegate* unmanaged<uint> _mkProg; static delegate* unmanaged<uint, int, byte**, int*, void> _src; static delegate* unmanaged<uint, void> _compile, _link, _use, _bindVao; static delegate* unmanaged<uint, uint, void> _attach; static delegate* unmanaged<uint, int, int*, void> _shIv, _prIv; static delegate* unmanaged<uint, int, int*, byte*, void> _shLog, _prLog;
    static delegate* unmanaged<uint, byte*, int> _loc; static delegate* unmanaged<int, int, void> _u1i, _pix; static delegate* unmanaged<int, float, void> _u1f; static delegate* unmanaged<int, float, float, void> _u2f; static delegate* unmanaged<int, float, float, float, float, void> _u4f;
    static delegate* unmanaged<int, int, int, int, int, int, void*, void> _read; static delegate* unmanaged<int, nint, void*, int, void> _bufData; static delegate* unmanaged<int, nint, nint, int, void*> _map; static delegate* unmanaged<int, byte> _unmap; static delegate* unmanaged<byte, byte, byte, byte, void> _mask; static delegate* unmanaged<int> _err;
    static bool _loaded;
    static void Load()
    {
        if (_loaded) return; void* P(string n) { var p = Proc(n); if (p == 0) throw new InvalidOperationException("This graphics driver is missing " + n); return (void*)p; }
        _genTex = (delegate* unmanaged<int, uint*, void>)P("glGenTextures"); _delTex = (delegate* unmanaged<int, uint*, void>)P("glDeleteTextures"); _genFbo = (delegate* unmanaged<int, uint*, void>)P("glGenFramebuffers"); _delFbo = (delegate* unmanaged<int, uint*, void>)P("glDeleteFramebuffers"); _genVao = (delegate* unmanaged<int, uint*, void>)P("glGenVertexArrays"); _genBuf = (delegate* unmanaged<int, uint*, void>)P("glGenBuffers"); _delBuf = (delegate* unmanaged<int, uint*, void>)P("glDeleteBuffers");
        _bindTex = (delegate* unmanaged<int, uint, void>)P("glBindTexture"); _bindFbo = (delegate* unmanaged<int, uint, void>)P("glBindFramebuffer"); _bindBuf = (delegate* unmanaged<int, uint, void>)P("glBindBuffer"); _texImg = (delegate* unmanaged<int, int, int, int, int, int, int, int, void*, void>)P("glTexImage2D"); _texSub = (delegate* unmanaged<int, int, int, int, int, int, int, int, void*, void>)P("glTexSubImage2D"); _texPar = (delegate* unmanaged<int, int, int, void>)P("glTexParameteri");
        _active = (delegate* unmanaged<int, void>)P("glActiveTexture"); _enable = (delegate* unmanaged<int, void>)P("glEnable"); _disable = (delegate* unmanaged<int, void>)P("glDisable"); _genMip = (delegate* unmanaged<int, void>)P("glGenerateMipmap"); _readBuf = (delegate* unmanaged<int, void>)P("glReadBuffer"); _fboTex = (delegate* unmanaged<int, int, int, uint, int, void>)P("glFramebufferTexture2D"); _fboStat = (delegate* unmanaged<int, int>)P("glCheckFramebufferStatus");
        _viewport = (delegate* unmanaged<int, int, int, int, void>)P("glViewport"); _clearCol = (delegate* unmanaged<float, float, float, float, void>)P("glClearColor"); _clear = (delegate* unmanaged<int, void>)P("glClear"); _draw = (delegate* unmanaged<int, int, int, void>)P("glDrawArrays"); _mkShader = (delegate* unmanaged<int, uint>)P("glCreateShader"); _mkProg = (delegate* unmanaged<uint>)P("glCreateProgram"); _src = (delegate* unmanaged<uint, int, byte**, int*, void>)P("glShaderSource");
        _compile = (delegate* unmanaged<uint, void>)P("glCompileShader"); _link = (delegate* unmanaged<uint, void>)P("glLinkProgram"); _use = (delegate* unmanaged<uint, void>)P("glUseProgram"); _bindVao = (delegate* unmanaged<uint, void>)P("glBindVertexArray"); _attach = (delegate* unmanaged<uint, uint, void>)P("glAttachShader"); _shIv = (delegate* unmanaged<uint, int, int*, void>)P("glGetShaderiv"); _prIv = (delegate* unmanaged<uint, int, int*, void>)P("glGetProgramiv"); _shLog = (delegate* unmanaged<uint, int, int*, byte*, void>)P("glGetShaderInfoLog"); _prLog = (delegate* unmanaged<uint, int, int*, byte*, void>)P("glGetProgramInfoLog");
        _loc = (delegate* unmanaged<uint, byte*, int>)P("glGetUniformLocation"); _u1i = (delegate* unmanaged<int, int, void>)P("glUniform1i"); _u1f = (delegate* unmanaged<int, float, void>)P("glUniform1f"); _u2f = (delegate* unmanaged<int, float, float, void>)P("glUniform2f"); _u4f = (delegate* unmanaged<int, float, float, float, float, void>)P("glUniform4f"); _pix = (delegate* unmanaged<int, int, void>)P("glPixelStorei");
        _read = (delegate* unmanaged<int, int, int, int, int, int, void*, void>)P("glReadPixels"); _bufData = (delegate* unmanaged<int, nint, void*, int, void>)P("glBufferData"); _map = (delegate* unmanaged<int, nint, nint, int, void*>)P("glMapBufferRange"); _unmap = (delegate* unmanaged<int, byte>)P("glUnmapBuffer"); _mask = (delegate* unmanaged<byte, byte, byte, byte, void>)P("glColorMask"); _err = (delegate* unmanaged<int>)P("glGetError"); _loaded = true;
    }

    public const int TEX = 0x0DE1, FBO = 0x8D40, PACK = 0x88EB; public const int RGBA8 = 0x8058, RGB10 = 0x8059, R8 = 0x8229, RG8 = 0x822B;
    public static (int fmt, int type) Fmt(int f) => f switch { R8 => (0x1903, 0x1401), RG8 => (0x8227, 0x1401), RGB10 => (0x1908, 0x8368), _ => (0x1908, 0x1401) };

    /// <summary>A picture on the graphics card that can be drawn into. Row 0 is always the top.</summary>
    public sealed class Tex : IDisposable
    {
        public uint Id, Fb; public int W, H, F; public bool Mips;
        public Tex(int w, int h, int f = RGB10)
        {
            W = w; H = h; F = f; uint t, b; _genTex(1, &t); Id = t; _bindTex(TEX, t); var (fm, ty) = Fmt(f); _texImg(TEX, 0, f, w, h, 0, fm, ty, null); Wrap(false); Par(0x2801, 0x2601); Par(0x2800, 0x2601);
            _genFbo(1, &b); Fb = b; _bindFbo(FBO, b); _fboTex(FBO, 0x8CE0, TEX, t, 0); if (_fboStat(FBO) != 0x8CD5) throw new InvalidOperationException("The graphics card could not make a picture buffer."); _clearCol(0, 0, 0, 1); _clear(0x4000);
        }
        static void Par(int k, int v) => _texPar(TEX, k, v);
        public void Wrap(bool mirror) { _bindTex(TEX, Id); Par(0x2802, mirror ? 0x8370 : 0x812F); Par(0x2803, mirror ? 0x8370 : 0x812F); }
        public void MakeMips() { _bindTex(TEX, Id); Par(0x2801, 0x2703); _genMip(TEX); Mips = true; }
        public void NoMips() { if (!Mips) return; _bindTex(TEX, Id); Par(0x2801, 0x2601); Mips = false; }
        public void Upload(byte* p) { _bindTex(TEX, Id); _pix(0x0CF5, 1); var (fm, ty) = Fmt(F); _texSub(TEX, 0, 0, 0, W, H, fm, ty, p); }
        public void Clear() { _bindFbo(FBO, Fb); _viewport(0, 0, W, H); _clearCol(0, 0, 0, 1); _clear(0x4000); }
        public byte[] Read() { _bindFbo(FBO, Fb); _pix(0x0D05, 1); int n = F == R8 ? 1 : F == RG8 ? 2 : 4; var b = new byte[W * H * n]; var (fm, _) = Fmt(F); fixed (byte* p = b) _read(0, 0, W, H, fm, 0x1401, p); return b; }
        public void Dispose() { uint t = Id, b = Fb; _delTex(1, &t); _delFbo(1, &b); }
    }

    /// <summary>A small ring of buffers so reading a frame back never stalls the next one.</summary>
    public sealed class Reader(int slots) : IDisposable
    {
        readonly uint[] _b = new uint[slots]; readonly int[] _n = new int[slots];
        public void Start(int slot, params Tex[] t)
        {
            int total = t.Sum(x => x.W * x.H * (x.F == R8 ? 1 : 2)); if (_b[slot] == 0) { uint b; _genBuf(1, &b); _b[slot] = b; _bindBuf(PACK, b); _bufData(PACK, total, null, 0x88E1); } else _bindBuf(PACK, _b[slot]);
            _n[slot] = total; nint at = 0; _pix(0x0D05, 1); foreach (var x in t) { _bindFbo(FBO, x.Fb); _read(0, 0, x.W, x.H, Fmt(x.F).fmt, 0x1401, (void*)at); at += x.W * x.H * (x.F == R8 ? 1 : 2); } _bindBuf(PACK, 0);
        }
        public void Finish(int slot, byte[] into) { _bindBuf(PACK, _b[slot]); var p = _map(PACK, 0, _n[slot], 1); if (p != null) { new ReadOnlySpan<byte>(p, _n[slot]).CopyTo(into); _unmap(PACK); } _bindBuf(PACK, 0); }
        public void Dispose() { foreach (var x in _b) { uint b = x; if (b != 0) _delBuf(1, &b); } }
    }

    public sealed class Prog
    {
        readonly uint _id; readonly Dictionary<string, int> _l = new(); int _unit;
        public Prog(string frag)
        {
            const string v = "#version 330 core\nout vec2 uv; uniform float FlipY; void main(){ vec2 p=vec2(float((gl_VertexID&1)<<2)-1.0,float((gl_VertexID&2)<<1)-1.0); uv=p*0.5+0.5; if(FlipY>0.5) uv.y=1.0-uv.y; gl_Position=vec4(p,0.0,1.0); }";
            _id = _mkProg(); foreach (var (type, text) in new[] { (0x8B31, v), (0x8B30, "#version 330 core\n" + frag) })
            {
                uint s = _mkShader(type); var b = Encoding.UTF8.GetBytes(text); fixed (byte* q = b) { byte* a = q; int n = b.Length; _src(s, 1, &a, &n); } _compile(s); int ok; _shIv(s, 0x8B81, &ok); if (ok == 0) { byte* log = stackalloc byte[2048]; int n; _shLog(s, 2047, &n, log); throw new InvalidOperationException("shader: " + Encoding.UTF8.GetString(log, n)); } _attach(_id, s);
            }
            _link(_id); int lk; _prIv(_id, 0x8B82, &lk); if (lk == 0) { byte* log = stackalloc byte[2048]; int n; _prLog(_id, 2047, &n, log); throw new InvalidOperationException("shader link: " + Encoding.UTF8.GetString(log, n)); }
        }
        int L(string n) { if (_l.TryGetValue(n, out var i)) return i; fixed (byte* p = Encoding.ASCII.GetBytes(n + "\0")) return _l[n] = _loc(_id, p); }
        public Prog Use() { _use(_id); _unit = 0; return this; }
        public Prog Set(string n, double a) { _u1f(L(n), (float)a); return this; }
        public Prog Int(string n, int a) { _u1i(L(n), a); return this; }
        public Prog Set(string n, double a, double b) { _u2f(L(n), (float)a, (float)b); return this; }
        public Prog Set(string n, double a, double b, double c, double d) { _u4f(L(n), (float)a, (float)b, (float)c, (float)d); return this; }
        public Prog Tex(string n, Tex t) { _active(0x84C0 + _unit); _bindTex(TEX, t.Id); _u1i(L(n), _unit++); return this; }
        public void Draw(Tex to) { Set("FlipY", 0); _bindFbo(FBO, to.Fb); _viewport(0, 0, to.W, to.H); _draw(4, 0, 3); }
        public void DrawWindow(int w, int h) { Set("FlipY", 1); _bindFbo(FBO, 0); _viewport(0, 0, w, h); _draw(4, 0, 3); }
    }
    /// <summary>What is about to be shown in the window, bottom row first (for automated checks).</summary>
    public static byte[] ReadWindow(int w, int h) { var b = new byte[w * h * 4]; _bindFbo(FBO, 0); _pix(0x0D05, 1); fixed (byte* p = b) _read(0, 0, w, h, 0x1908, 0x1401, p); return b; }
    static uint NewVao() { uint v; _genVao(1, &v); return v; }
    [ThreadStatic] static uint _vao;
    /// <summary>Put things back the way the compositor expects after the video player has been drawing.</summary>
    public static void Reset() { if (_vao == 0) _vao = NewVao(); _bindVao(_vao); _disable(0x0BE2); _disable(0x0C11); _disable(0x0B71); _disable(0x0B44); _disable(0x8DB9); _mask(1, 1, 1, 1); _bindBuf(PACK, 0); _bindBuf(0x88EC, 0); _pix(0x0D02, 0); _pix(0x0CF2, 0); _active(0x84C0); }
    public static int Error() => _err();
}
