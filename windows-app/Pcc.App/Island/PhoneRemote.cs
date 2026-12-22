// Phone as remote: the Phone tab's page gets a trackpad, a keyboard and media keys. The phone keeps
// one live connection (a WebSocket on the same secret address) and sends small messages; this turns
// them into mouse moves, clicks, scrolling, typing and media keys on the PC.
// Off unless Settings > Island > "Phone as remote" is on, and only while sharing is running (home
// Wi-Fi, secret address that changes each time). The island says when a phone connects and leaves.
// Like any typed input, it can't reach windows running as administrator.
using System;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pcc.App.Island;

static class PhoneRemote
{
    // ===== The live connection (a minimal WebSocket: text messages from the phone, no replies needed) =====

    public static async Task<bool> Handshake(NetworkStream s, string key)
    {
        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n");
        await s.WriteAsync(head);
        return true;
    }

    /// <summary>Reads messages until the phone goes; each text message is handed to onMessage.</summary>
    public static async Task Run(NetworkStream s, byte[] already, Action<string> onMessage)
    {
        var input = new Prefixed(already, s);
        var msg = new MemoryStream();
        while (true)
        {
            var h = new byte[2];
            if (!await Fill(input, h)) return;
            bool fin = (h[0] & 0x80) != 0;
            int op = h[0] & 0x0F;
            bool masked = (h[1] & 0x80) != 0;
            long len = h[1] & 0x7F;
            if (len == 126) { var b = new byte[2]; if (!await Fill(input, b)) return; len = (b[0] << 8) | b[1]; }
            else if (len == 127) { var b = new byte[8]; if (!await Fill(input, b)) return; len = 0; foreach (var x in b) len = (len << 8) | x; }
            if (len > 64 * 1024) return;   // nothing the remote sends is that big
            var mask = new byte[4];
            if (masked && !await Fill(input, mask)) return;
            var data = new byte[len];
            if (!await Fill(input, data)) return;
            if (masked) for (int i = 0; i < data.Length; i++) data[i] ^= mask[i % 4];
            if (op == 8) return;                                   // close
            if (op == 9) { await Pong(s, data); continue; }        // ping
            if (op is 1 or 0) { msg.Write(data); if (fin) { onMessage(Encoding.UTF8.GetString(msg.ToArray())); msg.SetLength(0); } }
        }
    }

    /// <summary>Sends one text message to the phone (servers don't mask their frames).</summary>
    public static async Task SendText(Stream s, string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var head = data.Length < 126 ? new byte[] { 0x81, (byte)data.Length }
            : new byte[] { 0x81, 126, (byte)(data.Length >> 8), (byte)data.Length };
        if (data.Length > 65535) return;
        var f = new byte[head.Length + data.Length]; head.CopyTo(f, 0); data.CopyTo(f, head.Length);
        await s.WriteAsync(f);
    }

    static async Task Pong(NetworkStream s, byte[] data)
    {
        if (data.Length > 125) return;
        var f = new byte[2 + data.Length]; f[0] = 0x8A; f[1] = (byte)data.Length; data.CopyTo(f, 2);
        await s.WriteAsync(f);
    }

    static async Task<bool> Fill(Prefixed s, byte[] b)
    {
        int got = 0;
        while (got < b.Length) { int n = await s.ReadAsync(b, got, b.Length - got); if (n == 0) return false; got += n; }
        return true;
    }

    // Bytes already read with the request head come first, then the network.
    sealed class Prefixed(byte[] first, NetworkStream s)
    {
        int _at;
        public async Task<int> ReadAsync(byte[] b, int off, int count)
        {
            if (_at < first.Length) { int n = Math.Min(count, first.Length - _at); Array.Copy(first, _at, b, off, n); _at += n; return n; }
            return await s.ReadAsync(b.AsMemory(off, count));
        }
    }

    // ===== Turning messages into input =====

    static double _carryX, _carryY, _carryWheel, _carryHWheel;

    /// <summary>One message from the phone: { t: "m" | "c" | "d" | "s" | "k" | "key" | "media", ... }.</summary>
    public static void Handle(string json)
    {
        using var d = JsonDocument.Parse(json);
        var m = d.RootElement;
        string t = m.TryGetProperty("t", out var tv) ? tv.GetString() ?? "" : "";
        double N(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        string S(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (t)
        {
            case "m":   // move by (dx, dy) pixels
            {
                _carryX += Math.Clamp(N("dx"), -400, 400); _carryY += Math.Clamp(N("dy"), -400, 400);
                int ix = (int)Math.Truncate(_carryX), iy = (int)Math.Truncate(_carryY);
                _carryX -= ix; _carryY -= iy;
                if (ix != 0 || iy != 0) Mouse(MOUSEEVENTF_MOVE, ix, iy, 0);
                break;
            }
            case "c":   // click: l(eft) / r(ight) / m(iddle), optionally double
            {
                var (down, up) = S("b") switch { "r" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP), "m" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP), _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP) };
                int times = N("n") >= 2 ? 2 : 1;
                for (int i = 0; i < times; i++) { Mouse(down, 0, 0, 0); Mouse(up, 0, 0, 0); }
                break;
            }
            case "d":   // press or let go of a button (down: true/false; b: l / r), for dragging and selecting
            {
                bool down = m.TryGetProperty("down", out var dn) && dn.ValueKind == JsonValueKind.True;
                bool right = S("b") == "r";
                Mouse(right ? (down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP) : (down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP), 0, 0, 0);
                break;
            }
            case "s":   // scroll: dy > 0 scrolls down the page, dx sideways
            {
                _carryWheel += -N("dy") * 4; _carryHWheel += N("dx") * 4;
                int w = (int)Math.Truncate(_carryWheel), hw = (int)Math.Truncate(_carryHWheel);
                _carryWheel -= w; _carryHWheel -= hw;
                if (w != 0) Mouse(MOUSEEVENTF_WHEEL, 0, 0, w);
                if (hw != 0) Mouse(MOUSEEVENTF_HWHEEL, 0, 0, hw);
                break;
            }
            case "k":   // type this text
                TypeText(S("text"));
                break;
            case "key":
            {
                ushort vk = S("k") switch
                {
                    "enter" => 0x0D, "back" => 0x08, "tab" => 0x09, "esc" => 0x1B, "space" => 0x20, "del" => 0x2E,
                    "left" => 0x25, "up" => 0x26, "right" => 0x27, "down" => 0x28, "home" => 0x24, "end" => 0x23,
                    "pgup" => 0x21, "pgdn" => 0x22, "win" => 0x5B, "f5" => 0x74,
                    // one letter or digit, for shortcuts like ctrl + c or win + d
                    { Length: 1 } one when char.IsAsciiLetterOrDigit(one[0]) => (ushort)char.ToUpperInvariant(one[0]),
                    _ => 0,
                };
                if (vk != 0) Key(vk, S("mod"));
                break;
            }
            case "media":
            {
                ushort vk = S("k") switch { "play" => 0xB3, "next" => 0xB0, "prev" => 0xB1, "up" => 0xAF, "down" => 0xAE, "mute" => 0xAD, _ => 0 };
                if (vk != 0) Key(vk, "");
                break;
            }
        }
    }

    static void Mouse(uint flags, int dx, int dy, int data)
    {
        var i = new INPUT { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags, dwExtraInfo = Tag } } };
        SendInput(1, [i], Marshal.SizeOf<INPUT>());
    }

    static void Key(ushort vk, string mod)
    {
        ushort m = mod switch { "ctrl" => 0x11, "alt" => 0x12, "shift" => 0x10, "win" => 0x5B, _ => 0 };
        var list = new System.Collections.Generic.List<INPUT>();
        void K(ushort v, bool up) => list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = v, dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (Extended(v) ? KEYEVENTF_EXTENDEDKEY : 0), dwExtraInfo = Tag } } });
        if (m != 0) K(m, false);
        K(vk, false); K(vk, true);
        if (m != 0) K(m, true);
        SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
    }

    static bool Extended(ushort vk) => vk is >= 0x21 and <= 0x2E or 0x5B;

    static void TypeText(string text)
    {
        if (text.Length > 2000) text = text[..2000];
        var list = new System.Collections.Generic.List<INPUT>();
        foreach (char ch in text.Replace("\r\n", "\n"))
        {
            if (ch == '\n') { list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = 0x0D, dwExtraInfo = Tag } } }); list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = 0x0D, dwFlags = KEYEVENTF_KEYUP, dwExtraInfo = Tag } } }); continue; }
            list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE, dwExtraInfo = Tag } } });
            list.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, dwExtraInfo = Tag } } });
        }
        if (list.Count > 0) SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
    }

    static readonly IntPtr Tag = (IntPtr)0x50434333;   // "PCC3": PCC's own hooks can tell these apart
    const uint MOUSEEVENTF_MOVE = 0x1, MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4, MOUSEEVENTF_RIGHTDOWN = 0x8, MOUSEEVENTF_RIGHTUP = 0x10,
        MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40, MOUSEEVENTF_WHEEL = 0x800, MOUSEEVENTF_HWHEEL = 0x1000;
    const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;

    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
}
