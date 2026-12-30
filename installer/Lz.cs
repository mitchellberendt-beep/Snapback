using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

// The compressor that is built into Windows 8 and later, so the installer needs nothing else.
static class Lz
{
    [DllImport("cabinet", SetLastError = true)] static extern bool CreateCompressor(uint a, IntPtr r, out IntPtr h);
    [DllImport("cabinet", SetLastError = true)] static extern bool SetCompressorInformation(IntPtr h, int c, ref uint v, IntPtr n);
    [DllImport("cabinet", SetLastError = true)] static extern bool Compress(IntPtr h, byte[] i, IntPtr n, byte[] o, IntPtr m, out IntPtr w);
    [DllImport("cabinet")] static extern bool CloseCompressor(IntPtr h);
    [DllImport("cabinet", SetLastError = true)] static extern bool CreateDecompressor(uint a, IntPtr r, out IntPtr h);
    [DllImport("cabinet", SetLastError = true)] static extern bool Decompress(IntPtr h, byte[] i, IntPtr n, byte[] o, IntPtr m, out IntPtr w);
    [DllImport("cabinet")] static extern bool CloseDecompressor(IntPtr h);
    public static byte[] Pack(byte[] b)
    {
        IntPtr h, w; if (!CreateCompressor(5, IntPtr.Zero, out h)) throw new IOException("compressor " + Marshal.GetLastWin32Error());
        try { uint bs = 64u << 20; SetCompressorInformation(h, 1, ref bs, (IntPtr)4); var o = new byte[b.Length + (1 << 20)]; if (!Compress(h, b, (IntPtr)b.Length, o, (IntPtr)o.Length, out w)) throw new IOException("compress " + Marshal.GetLastWin32Error()); Array.Resize(ref o, (int)w); return o; }
        finally { CloseCompressor(h); }
    }
    public static byte[] Unpack(byte[] b, int size)
    {
        IntPtr h, w; if (!CreateDecompressor(5, IntPtr.Zero, out h)) throw new IOException("decompressor " + Marshal.GetLastWin32Error());
        try { var o = new byte[size]; if (!Decompress(h, b, (IntPtr)b.Length, o, (IntPtr)size, out w) || (int)w != size) throw new IOException("The installer is damaged. Download it again."); return o; }
        finally { CloseDecompressor(h); }
    }
    public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", ""); }
}

class PFile { public string Path; public long Size; public byte[] Sha; }
class Seg { public int File; public long At; public int Len; }
class Block { public long At; public int Packed, Size; public List<Seg> Segs = new List<Seg>(); }

// What is stuck on the end of the installer: blocks, then the list of files, then 28 bytes that say where the list is.
class Payload
{
    public const string Mark = "SNAPBK01"; public string Version = ""; public List<PFile> Files = new List<PFile>(); public List<Block> Blocks = new List<Block>(); public long Stub;
    public static Payload Read(string exe)
    {
        using (var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read)) using (var r = new BinaryReader(f, Encoding.UTF8))
        {
            if (f.Length < 28) return null; f.Position = f.Length - 28; long stub = r.ReadInt64(), at = r.ReadInt64(); r.ReadInt32(); if (Encoding.ASCII.GetString(r.ReadBytes(8)) != Mark) return null;
            var p = new Payload { Stub = stub }; f.Position = at; p.Version = r.ReadString(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) p.Files.Add(new PFile { Path = r.ReadString(), Size = r.ReadInt64(), Sha = r.ReadBytes(32) });
            n = r.ReadInt32(); for (int i = 0; i < n; i++) { var b = new Block { At = r.ReadInt64(), Packed = r.ReadInt32(), Size = r.ReadInt32() }; int k = r.ReadInt32(); for (int j = 0; j < k; j++) b.Segs.Add(new Seg { File = r.ReadInt32(), At = r.ReadInt64(), Len = r.ReadInt32() }); p.Blocks.Add(b); } return p;
        }
    }
    public long Total { get { long t = 0; foreach (var f in Files) t += f.Size; return t; } }
    public void Extract(string exe, string dir, Action<double> progress)
    {
        var root = System.IO.Path.GetFullPath(dir).TrimEnd('\\') + "\\"; var names = new string[Files.Count];
        for (int i = 0; i < Files.Count; i++) { names[i] = System.IO.Path.GetFullPath(root + Files[i].Path); if (!names[i].StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("bad path"); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(names[i])); using (var f = File.Create(names[i])) f.SetLength(Files[i].Size); }
        long done = 0, all = Total; var gate = new object();
        Parallel.ForEach(Blocks, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) }, b =>
        {
            byte[] z; using (var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read)) { f.Position = b.At; z = new BinaryReader(f).ReadBytes(b.Packed); } var u = Lz.Unpack(z, b.Size); int p = 0;
            foreach (var s in b.Segs) { using (var f = new FileStream(names[s.File], FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { f.Position = s.At; f.Write(u, p, s.Len); } p += s.Len; }
            lock (gate) { done += b.Size; progress(done / (double)all * 0.93); }
        });
        int ok = 0; Parallel.For(0, Files.Count, i => { using (var f = File.OpenRead(names[i])) using (var h = SHA256.Create()) if (Lz.Hex(h.ComputeHash(f)) != Lz.Hex(Files[i].Sha)) throw new IOException("The installer is damaged. Download it again."); lock (gate) { ok++; progress(0.93 + 0.05 * ok / Files.Count); } });
    }
}
