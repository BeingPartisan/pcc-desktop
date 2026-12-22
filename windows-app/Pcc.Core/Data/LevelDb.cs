// Reads the dashboard's saved data (localStorage) straight from a Chromium/Electron profile, so
// moving from Electron PCC brings across everything up to the moment it was closed, not just the
// last daily backup. Chromium keeps localStorage in a LevelDB folder ("Local Storage\leveldb"):
//   *.log   recent writes (a write-ahead log)       *.ldb  sorted tables (blocks, often Snappy-compressed)
// This reads both, keeps the newest version of each key, and drops deleted ones. Read-only: the
// files are opened shared and never changed. Keys look like "_<origin>\0<1 byte encoding><key>",
// values "<1 byte encoding><text>" (0 = UTF-16LE, 1 = Latin-1).
using System.Buffers.Binary;
using System.Text;

namespace Pcc.Core.Data;

public static class LevelDb
{
    /// <summary>Every live key and value in the folder (newest version wins).</summary>
    public static Dictionary<byte[], byte[]> ReadAll(string dir)
    {
        var best = new Dictionary<string, (ulong seq, bool del, byte[] key, byte[] val)>();
        void Put(byte[] key, ulong seq, bool del, byte[] val)
        {
            var k = Convert.ToBase64String(key);
            if (!best.TryGetValue(k, out var old) || seq >= old.seq) best[k] = (seq, del, key, val);
        }
        foreach (var f in Directory.GetFiles(dir))
        {
            var name = Path.GetFileName(f);
            byte[] bytes;
            try { using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); bytes = new byte[fs.Length]; fs.ReadExactly(bytes); }
            catch { continue; }
            if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) ReadLog(bytes, Put);
            else if (name.EndsWith(".ldb", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".sst", StringComparison.OrdinalIgnoreCase)) ReadTable(bytes, Put);
        }
        return best.Values.Where(v => !v.del).ToDictionary(v => v.key, v => v.val, ByteComparer.Instance);
    }

    // --- the log: 32 KB blocks of records, put together into write batches ---
    static void ReadLog(byte[] b, Action<byte[], ulong, bool, byte[]> put)
    {
        const int Block = 32768;
        var rec = new MemoryStream();
        int pos = 0;
        while (pos + 7 <= b.Length)
        {
            int left = Block - pos % Block;
            if (left < 7) { pos += left; continue; }
            int len = b[pos + 4] | b[pos + 5] << 8;
            byte type = b[pos + 6];
            if (type == 0 || pos + 7 + len > b.Length) { pos += left; rec.SetLength(0); continue; }
            rec.Write(b, pos + 7, len);
            pos += 7 + len;
            if (type is 1 or 4) { try { ReadBatch(rec.ToArray(), put); } catch { } rec.SetLength(0); }   // FULL or LAST
            else if (type is not (2 or 3)) rec.SetLength(0);
        }
    }

    static void ReadBatch(byte[] b, Action<byte[], ulong, bool, byte[]> put)
    {
        ulong seq = BinaryPrimitives.ReadUInt64LittleEndian(b);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8));
        int p = 12;
        for (uint i = 0; i < count && p < b.Length; i++, seq++)
        {
            byte tag = b[p++];
            var key = Bytes(b, ref p);
            if (tag == 1) put(key, seq, false, Bytes(b, ref p));
            else put(key, seq, true, []);
        }
    }

    // --- sorted tables: footer -> index block -> data blocks ---
    static void ReadTable(byte[] b, Action<byte[], ulong, bool, byte[]> put)
    {
        if (b.Length < 48 || BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(b.Length - 8)) != 0xdb4775248b80fb57UL) return;
        int p = b.Length - 48;
        Varint(b, ref p); Varint(b, ref p);                    // metaindex (not needed)
        long indexOffset = (long)Varint(b, ref p), indexSize = (long)Varint(b, ref p);
        foreach (var (_, handle) in Block(b, indexOffset, indexSize))
        {
            int hp = 0;
            long off = (long)Varint(handle, ref hp), size = (long)Varint(handle, ref hp);
            foreach (var (ikey, val) in Block(b, off, size))
            {
                if (ikey.Length < 8) continue;
                ulong trailer = BinaryPrimitives.ReadUInt64LittleEndian(ikey.AsSpan(ikey.Length - 8));
                put(ikey[..^8], trailer >> 8, (trailer & 0xff) == 0, val);
            }
        }
    }

    static IEnumerable<(byte[] key, byte[] val)> Block(byte[] file, long offset, long size)
    {
        if (offset < 0 || offset + size + 5 > file.Length) yield break;
        var raw = file.AsSpan((int)offset, (int)size).ToArray();
        byte kind = file[offset + size];
        var data = kind == 1 ? Snappy.Decompress(raw) : raw;
        int restarts = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Length - 4));
        int end = data.Length - 4 - 4 * restarts;
        int p = 0;
        var key = Array.Empty<byte>();
        while (p < end)
        {
            int shared = (int)Varint(data, ref p), own = (int)Varint(data, ref p), vlen = (int)Varint(data, ref p);
            var k = new byte[shared + own];
            Array.Copy(key, k, shared);
            Array.Copy(data, p, k, shared, own);
            p += own;
            var v = data.AsSpan(p, vlen).ToArray();
            p += vlen;
            key = k;
            yield return (k, v);
        }
    }

    static ulong Varint(byte[] b, ref int p)
    {
        ulong r = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte x = b[p++];
            r |= (ulong)(x & 0x7f) << shift;
            if (x < 0x80) break;
        }
        return r;
    }

    static byte[] Bytes(byte[] b, ref int p)
    {
        int n = (int)Varint(b, ref p);
        var r = b.AsSpan(p, n).ToArray();
        p += n;
        return r;
    }

    sealed class ByteComparer : IEqualityComparer<byte[]>
    {
        public static readonly ByteComparer Instance = new();
        public bool Equals(byte[]? a, byte[]? b) => a.AsSpan().SequenceEqual(b);
        public int GetHashCode(byte[] o) { var h = new HashCode(); h.AddBytes(o); return h.ToHashCode(); }
    }
}

/// <summary>Snappy decompression (the format LevelDB blocks use).</summary>
public static class Snappy
{
    public static byte[] Decompress(byte[] s)
    {
        int p = 0;
        ulong len = 0;
        for (int shift = 0; ; shift += 7) { byte x = s[p++]; len |= (ulong)(x & 0x7f) << shift; if (x < 0x80) break; }
        var o = new byte[len];
        int op = 0;
        while (p < s.Length)
        {
            byte tag = s[p++];
            int kind = tag & 3;
            if (kind == 0)
            {
                int n = tag >> 2;
                if (n >= 60) { int bytes = n - 59; n = 0; for (int i = 0; i < bytes; i++) n |= s[p++] << (8 * i); }
                n += 1;
                Array.Copy(s, p, o, op, n); p += n; op += n;
                continue;
            }
            int length, offset;
            if (kind == 1) { length = ((tag >> 2) & 7) + 4; offset = ((tag >> 5) << 8) | s[p++]; }
            else if (kind == 2) { length = (tag >> 2) + 1; offset = s[p] | s[p + 1] << 8; p += 2; }
            else { length = (tag >> 2) + 1; offset = s[p] | s[p + 1] << 8 | s[p + 2] << 16 | s[p + 3] << 24; p += 4; }
            for (int i = 0; i < length; i++, op++) o[op] = o[op - offset];   // may overlap
        }
        return o;
    }
}

/// <summary>localStorage for one site (origin), as key -> stored text.</summary>
public static class LocalStorageFile
{
    static string Text(ReadOnlySpan<byte> b) => b.Length == 0 ? "" : b[0] switch
    {
        0 => Encoding.Unicode.GetString(b[1..]),
        1 => Encoding.Latin1.GetString(b[1..]),
        _ => Encoding.UTF8.GetString(b),
    };

    public static Dictionary<string, string> Read(string leveldbDir, string origin)
    {
        var prefix = Encoding.UTF8.GetBytes("_" + origin + "\0");
        var result = new Dictionary<string, string>();
        foreach (var (k, v) in LevelDb.ReadAll(leveldbDir))
            if (k.Length > prefix.Length && k.AsSpan(0, prefix.Length).SequenceEqual(prefix))
                result[Text(k.AsSpan(prefix.Length))] = Text(v);
        return result;
    }
}
