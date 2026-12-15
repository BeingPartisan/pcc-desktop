// Lucide icons drawn exactly as NotchPixel draws them (spec section 6): 24-unit grid, stroke 1.75 units
// but never under 1.5 screen pixels, round caps and joins, top-left snapped to whole screen pixels.
// NotchPixel's own geometry is used for the icons it lists; anything else comes from PCC's Lucide set.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;

namespace Pcc.App.Island2;

static class NpIcons
{
    // NotchPixel's primitives (p: path, c: circle, r: round rect, l: line, pl: polyline), spec 6.
    static readonly Dictionary<string, string[]> Np = new()
    {
        ["Music"] = ["p:M9 18V5l12-2v13", "c:6,18,3", "c:18,16,3"],
        ["Folder"] = ["p:M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z"],
        ["Clipboard"] = ["r:8,2,8,4,1", "p:M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"],
        ["LayoutGrid"] = ["r:3,3,7,7,1", "r:14,3,7,7,1", "r:14,14,7,7,1", "r:3,14,7,7,1"],
        ["SlidersHorizontal"] = ["l:21,4,14,4", "l:10,4,3,4", "l:21,12,12,12", "l:8,12,3,12", "l:21,20,16,20", "l:12,20,3,20", "l:14,2,14,6", "l:8,10,8,14", "l:16,18,16,22"],
        ["Smartphone"] = ["r:5,2,14,20,2", "p:M12 18h.01"],
        ["Globe"] = ["c:12,12,10", "p:M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20", "p:M2 12h20"],
        ["Bell"] = ["p:M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9", "p:M10.3 21a1.94 1.94 0 0 0 3.4 0"],
        ["Headphones"] = ["p:M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3"],
        ["Terminal"] = ["pl:4,17 10,11 4,5", "l:12,19,20,19"],
        ["MessageCircle"] = ["p:M7.9 20A9 9 0 1 0 4 16.1L2 22Z"],
        ["GripHorizontal"] = ["c:12,9,1", "c:19,9,1", "c:5,9,1", "c:12,15,1", "c:19,15,1", "c:5,15,1"],
        ["Gauge"] = ["p:m12 14 4-4", "p:M3.34 19a10 10 0 1 1 17.32 0"],
        ["Palette"] = ["c:13.5,6.5,.5", "c:17.5,10.5,.5", "c:8.5,7.5,.5", "c:6.5,12.5,.5",
            "p:M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10c.926 0 1.648-.746 1.648-1.688 0-.437-.18-.835-.437-1.125-.29-.289-.438-.652-.438-1.125a1.64 1.64 0 0 1 1.668-1.668h1.996c3.051 0 5.555-2.503 5.555-5.554C21.965 6.012 17.461 2 12 2z"],
        ["Volume2"] = ["p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z", "p:M16 9a5 5 0 0 1 0 6", "p:M19.364 18.364a9 9 0 0 0 0-12.728"],
        ["Volume1"] = ["p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z", "p:M16 9a5 5 0 0 1 0 6"],
        ["VolumeX"] = ["p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z", "l:22,9,16,15", "l:16,9,22,15"],
        // Notifications / Shelf / Clipboard tabs (Lucide geometry for icons PCC's set lacks)
        ["ChevronDown"] = ["p:m6 9 6 6 6-6"],
        ["ListChecks"] = ["p:m3 17 2 2 4-4", "p:m3 7 2 2 4-4", "p:M13 6h8", "p:M13 12h8", "p:M13 18h8"],
        ["Trash"] = ["p:M3 6h18", "p:M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6", "p:M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"],
        ["GalleryHorizontal"] = ["p:M2 3v18", "r:6,3,12,18,2", "p:M22 3v18"],
        ["TrendingUp"] = ["pl:22,7 13.5,15.5 8.5,10.5 2,17", "pl:16,7 22,7 22,13"],
        ["Volume"] = ["p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z"],
        ["AlertTriangle"] = ["p:m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3", "p:M12 9v4", "p:M12 17h.01"],
    };

    static readonly ConcurrentDictionary<string, SKPath?> Cache = new();

    public static SKPath? Path(string name) => Cache.GetOrAdd(name, Build);

    static SKPath? Build(string name)
    {
        if (Np.TryGetValue(name, out var prims))
        {
            var p = new SKPath();
            foreach (var pr in prims) Add(p, pr);
            return p;
        }
        return Pcc.App.Island.LucideData.Paths.TryGetValue(name, out var d) ? SKPath.ParseSvgPathData(d) : null;
    }

    static float[] Nums(string s) => Array.ConvertAll(s.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries), x => float.Parse(x, CultureInfo.InvariantCulture));

    static void Add(SKPath p, string pr)
    {
        int c = pr.IndexOf(':');
        string kind = pr[..c], body = pr[(c + 1)..];
        switch (kind)
        {
            case "p": if (SKPath.ParseSvgPathData(body) is { } sp) p.AddPath(sp); break;
            case "c": { var n = Nums(body); p.AddCircle(n[0], n[1], n[2]); break; }
            case "r": { var n = Nums(body); p.AddRoundRect(SKRect.Create(n[0], n[1], n[2], n[3]), n[4], n[4]); break; }
            case "l": { var n = Nums(body); p.MoveTo(n[0], n[1]); p.LineTo(n[2], n[3]); break; }
            case "pl": { var n = Nums(body); p.MoveTo(n[0], n[1]); for (int i = 2; i + 1 < n.Length; i += 2) p.LineTo(n[i], n[i + 1]); break; }
        }
    }
}
