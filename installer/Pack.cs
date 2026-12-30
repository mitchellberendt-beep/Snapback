using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

// Pack.exe <stub.exe> <folder> <version> <out.exe>
static class Pack
{
    static int Main(string[] a)
    {
        string stub = a[0], dir = Path.GetFullPath(a[1]).TrimEnd('\\') + "\\"; var p = new Payload { Version = a[2] }; var all = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => Path.GetExtension(f)).ThenBy(f => f).ToList();
        foreach (var f in all) using (var s = File.OpenRead(f)) using (var h = SHA256.Create()) p.Files.Add(new PFile { Path = f.Substring(dir.Length), Size = s.Length, Sha = h.ComputeHash(s) });
        const int M = 64 << 20; var now = new Block(); Action flush = () => { if (now.Size > 0) p.Blocks.Add(now); now = new Block(); };
        Action<int, long, int> add = (file, at, len) => { now.Segs.Add(new Seg { File = file, At = at, Len = len }); now.Size += len; };
        // FFmpeg's two programs are nearly the same file, so matching slices share a block and the second costs almost nothing.
        int x = p.Files.FindIndex(f => f.Path == "ffmpeg.exe"), y = p.Files.FindIndex(f => f.Path == "ffprobe.exe");
        if (x >= 0 && y >= 0) for (long at = 0; at < Math.Max(p.Files[x].Size, p.Files[y].Size); at += M / 2) { foreach (int k in new[] { x, y }) { long left = p.Files[k].Size - at; if (left > 0) add(k, at, (int)Math.Min(M / 2, left)); } flush(); }
        for (int i = 0; i < p.Files.Count; i++) { if (x >= 0 && y >= 0 && (i == x || i == y)) continue; long at = 0; while (at < p.Files[i].Size) { int len = (int)Math.Min(M - now.Size, p.Files[i].Size - at); add(i, at, len); at += len; if (now.Size == M) flush(); } } flush();
        var packed = new byte[p.Blocks.Count][]; Parallel.For(0, p.Blocks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => { var b = p.Blocks[i]; var u = new byte[b.Size]; int o = 0; foreach (var s in b.Segs) using (var f = File.OpenRead(all[s.File])) { f.Position = s.At; int n = 0, k; while (n < s.Len && (k = f.Read(u, o + n, s.Len - n)) > 0) n += k; o += s.Len; } packed[i] = Lz.Pack(u); });
        using (var f = File.Create(a[3])) using (var w = new BinaryWriter(f, Encoding.UTF8))
        {
            w.Write(File.ReadAllBytes(stub)); w.Flush(); long len = f.Position; for (int i = 0; i < packed.Length; i++) { p.Blocks[i].At = f.Position; p.Blocks[i].Packed = packed[i].Length; w.Write(packed[i]); w.Flush(); }
            long at = f.Position; w.Write(p.Version); w.Write(p.Files.Count); foreach (var q in p.Files) { w.Write(q.Path); w.Write(q.Size); w.Write(q.Sha); } w.Write(p.Blocks.Count); foreach (var b in p.Blocks) { w.Write(b.At); w.Write(b.Packed); w.Write(b.Size); w.Write(b.Segs.Count); foreach (var s in b.Segs) { w.Write(s.File); w.Write(s.At); w.Write(s.Len); } }
            w.Write(len); w.Write(at); w.Write(0); w.Write(Encoding.ASCII.GetBytes(Payload.Mark)); Console.WriteLine("{0} files, {1:0} MB packed into {2:0} MB", p.Files.Count, p.Total / 1e6, f.Position / 1e6);
        }
        return 0;
    }
}
