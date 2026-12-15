// The island's Phone tab: pass files between this PC and your phone over your own Wi-Fi.
// Press Start sharing and scan the QR code: the phone opens a small page with your Shelf files to
// download, and can send photos, files and text back (files land on the Shelf, text is copied).
// Nothing goes through the internet. The address has a secret part that changes every time, it
// only answers on Private (home) networks, and it stops by itself after 30 minutes of quiet.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandPhone : IIslandTab
{
    const long MaxUpload = 500L * 1024 * 1024;
    readonly Log _log;
    readonly int _port;
    readonly string _inbox;
    internal readonly Func<IReadOnlyList<string>> _files;
    readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMinutes(1) };
    TcpListener? _listener;
    internal string _token = "", _url = "", _problem = "";
    DateTime _lastSeen, _lastRemote;
    internal int _received, _version;

    public string[] Tabs => ["phone"];
    public event Action? Changed;
    /// <summary>Files arrived from the phone (saved paths).</summary>
    public event Action<string[]>? FilesReceived;
    /// <summary>Text arrived from the phone.</summary>
    public event Action<string>? TextReceived;
    public bool Sharing => _listener != null;
    /// <summary>Settings > Island > Phone as remote: the page may move the mouse and type.</summary>
    public bool RemoteAllowed { get; set; }
    /// <summary>A phone started (true) or stopped (false) using the remote.</summary>
    public event Action<bool>? RemoteChanged;
    internal int _remotes;

    public IslandPhone(Log log, int port, string inbox, Func<IReadOnlyList<string>> shelfFiles)
    {
        _log = log; _port = port; _inbox = inbox; _files = shelfFiles;
        _idle.Tick += (_, _) => { if (Sharing && _remotes == 0 && DateTime.Now - _lastSeen > TimeSpan.FromMinutes(30) && DateTime.Now - _lastRemote > TimeSpan.FromMinutes(30)) Stop(); };
    }

    void Bump() { _version++; Changed?.Invoke(); }

    // ===== Start / stop =====

    /// <summary>The address the phone opens (test command).</summary>
    public string Url => _url;

    public void Start(bool anyNetwork = false)
    {
        _problem = "";
        if (Sharing) return;
        if (!anyNetwork && OnPublicNetwork()) { _problem = "You're on a Public network, so sharing stays off. On your home Wi-Fi, set the network to Private in Windows Settings."; Bump(); return; }
        var ip = LanAddress();
        if (ip == null) { _problem = "Connect to Wi-Fi first: your phone and PC need to be on the same network."; Bump(); return; }
        try
        {
            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.Start();
        }
        catch (Exception ex) { _listener = null; _problem = "Couldn't start sharing (the port is busy)."; _log.Warn("phone", ex.Message); Bump(); return; }
        _token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        _url = $"http://{ip}:{_port}/{_token}/";
        _lastSeen = DateTime.Now;
        _received = 0;
        _idle.Start();
        _ = Accept(_listener);
        _log.Info("phone", "sharing on the local network");
        Bump();
    }

    public void Stop()
    {
        if (_listener == null) return;
        try { _listener.Stop(); } catch { }
        _listener = null;
        _token = _url = "";
        _idle.Stop();
        _log.Info("phone", "sharing stopped");
        Bump();
    }

    static IPAddress? LanAddress()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            var p = n.GetIPProperties();
            if (!p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
            var a = p.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            if (a != null) return a.Address;
        }
        return null;
    }

    /// <summary>Windows' own label for the connected network: Public ones are cafés, airports, college Wi-Fi.</summary>
    static bool OnPublicNetwork()
    {
        try
        {
            var t = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
            if (t == null) return false;
            dynamic nlm = Activator.CreateInstance(t)!;
            bool anyPrivate = false, anyPublic = false;
            foreach (dynamic net in nlm.GetNetworks(1 /* connected */))
            {
                int cat = net.GetCategory();
                if (cat == 0) anyPublic = true; else anyPrivate = true;
            }
            return anyPublic && !anyPrivate;
        }
        catch { return false; }
    }

    // ===== The little web server =====

    async Task Accept(TcpListener l)
    {
        while (true)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(); } catch { return; }
            _ = Task.Run(() => Serve(c));
        }
    }

    async Task Serve(TcpClient c)
    {
        using (c)
        {
            try
            {
                c.ReceiveTimeout = c.SendTimeout = 30000;
                var s = c.GetStream();
                var (method, path, headers, extra) = await ReadHead(s);
                if (method == "") return;
                string prefix = "/" + _token + "/";
                if (_token == "" || !path.StartsWith(prefix, StringComparison.Ordinal)) { await Send(s, 404, "text/plain", "Not here."u8.ToArray()); return; }
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => _lastSeen = DateTime.Now));
                string rest = path[prefix.Length..];
                string query = "";
                int q = rest.IndexOf('?');
                if (q >= 0) { query = rest[(q + 1)..]; rest = rest[..q]; }
                long length = headers.TryGetValue("content-length", out var cl) && long.TryParse(cl, out var n) ? n : 0;

                if (method == "GET" && rest == "") { await Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page())); return; }
                if (method == "GET" && rest == "remote")
                {
                    await Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(RemoteAllowed ? RemotePage : "<p style='font:16px system-ui;padding:20px'>Phone as remote is off. Turn it on in PCC's Settings &gt; Island.</p>"));
                    return;
                }
                if (method == "GET" && rest == "live" && headers.TryGetValue("sec-websocket-key", out var wsKey))
                {
                    if (!RemoteAllowed) { await Send(s, 404, "text/plain", "Off."u8.ToArray()); return; }
                    await PhoneRemote.Handshake(s, wsKey);
                    c.ReceiveTimeout = 0;
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => { if (_remotes++ == 0) RemoteChanged?.Invoke(true); }));
                    _log.Info("phone", "a phone is using the remote");
                    try
                    {
                        await PhoneRemote.Run(s, extra, msg =>
                        {
                            if (!RemoteAllowed || !Sharing) throw new IOException("remote turned off");
                            try { PhoneRemote.Handle(msg); } catch (JsonException) { }
                            _lastRemote = DateTime.Now;
                        });
                    }
                    finally
                    {
                        _log.Info("phone", "the remote phone left");
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => { _lastSeen = DateTime.Now; if (--_remotes == 0) RemoteChanged?.Invoke(false); }));
                    }
                    return;
                }
                if (method == "GET" && rest.StartsWith("file/") && int.TryParse(rest[5..], out int i))
                {
                    var files = _files().Where(File.Exists).ToList();
                    if (i < 0 || i >= files.Count) { await Send(s, 404, "text/plain", "Gone."u8.ToArray()); return; }
                    await SendFile(s, files[i]);
                    return;
                }
                if (method == "POST" && rest == "upload")
                {
                    if (length <= 0 || length > MaxUpload) { await Send(s, 413, "text/plain", "Too big."u8.ToArray()); return; }
                    string name = Clean(WebUtility.UrlDecode(Param(query, "name")));
                    Directory.CreateDirectory(_inbox);
                    string target = Unique(Path.Combine(_inbox, name));
                    await using (var f = File.Create(target)) await Copy(extra, s, f, length);
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => { _received++; FilesReceived?.Invoke([target]); Bump(); }));
                    await Send(s, 200, "text/plain", "ok"u8.ToArray());
                    return;
                }
                if (method == "POST" && rest == "text")
                {
                    if (length <= 0 || length > 100_000) { await Send(s, 413, "text/plain", "Too long."u8.ToArray()); return; }
                    using var ms = new MemoryStream();
                    await Copy(extra, s, ms, length);
                    var text = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                    if (text != "") Application.Current?.Dispatcher.BeginInvoke(new Action(() => TextReceived?.Invoke(text)));
                    await Send(s, 200, "text/plain", "ok"u8.ToArray());
                    return;
                }
                await Send(s, 404, "text/plain", "Not here."u8.ToArray());
            }
            catch (Exception ex) { _log.Warn("phone", "a request failed: " + ex.Message); }
        }
    }

    static string Param(string query, string key) =>
        query.Split('&').Select(p => p.Split('=', 2)).FirstOrDefault(p => p[0] == key) is { Length: 2 } kv ? kv[1] : "";

    static string Clean(string name)
    {
        name = Path.GetFileName(name.Replace('\\', '/').Split('/').Last());
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        name = name.Trim().TrimStart('.');
        return name == "" ? $"from-phone-{DateTime.Now:yyyyMMdd-HHmmss}" : name.Length > 120 ? name[^120..] : name;
    }

    static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 2; ; i++) { var p = Path.Combine(dir, $"{stem} ({i}){ext}"); if (!File.Exists(p)) return p; }
    }

    /// <summary>Reads the request line and headers; returns any body bytes already read.</summary>
    static async Task<(string, string, Dictionary<string, string>, byte[])> ReadHead(NetworkStream s)
    {
        var buf = new byte[16 * 1024];
        int got = 0;
        while (got < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(got));
            if (n == 0) return ("", "", new(), []);
            got += n;
            int end = buf.AsSpan(0, got).IndexOf("\r\n\r\n"u8);
            if (end < 0) continue;
            var lines = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length < 2) return ("", "", new(), []);
            var h = new Dictionary<string, string>();
            foreach (var line in lines.Skip(1)) { int c = line.IndexOf(':'); if (c > 0) h[line[..c].Trim().ToLowerInvariant()] = line[(c + 1)..].Trim(); }
            return (first[0], first[1], h, buf[(end + 4)..got]);
        }
        return ("", "", new(), []);
    }

    static async Task Copy(byte[] already, NetworkStream s, Stream to, long length)
    {
        int first = (int)Math.Min(already.Length, length);
        await to.WriteAsync(already.AsMemory(0, first));
        long left = length - first;
        var buf = new byte[81920];
        while (left > 0)
        {
            int n = await s.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)));
            if (n == 0) throw new IOException("the phone stopped sending");
            await to.WriteAsync(buf.AsMemory(0, n));
            left -= n;
        }
    }

    static async Task Send(NetworkStream s, int code, string type, byte[] body)
    {
        string reason = code switch { 200 => "OK", 404 => "Not Found", 413 => "Payload Too Large", _ => "Error" };
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
        await s.WriteAsync(head);
        await s.WriteAsync(body);
    }

    static async Task SendFile(NetworkStream s, string path)
    {
        await using var f = File.OpenRead(path);
        string name = Path.GetFileName(path);
        string ascii = new(name.Select(ch => ch < 128 && ch != '"' ? ch : '_').ToArray());
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {f.Length}\r\n" +
            $"Content-Disposition: attachment; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(name)}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await s.WriteAsync(head);
        await f.CopyToAsync(s);
    }

    static string Size(long b) => b >= 1 << 30 ? $"{b / (double)(1 << 30):0.#} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0.#} MB" : $"{Math.Max(1, b / 1024)} KB";

    /// <summary>The page the phone sees.</summary>
    string Page()
    {
        var files = _files().Where(File.Exists).ToList();
        var list = new StringBuilder();
        for (int i = 0; i < files.Count; i++)
            list.Append($"<a class=f href=\"file/{i}\" download><span>{WebUtility.HtmlEncode(Path.GetFileName(files[i]))}</span><small>{Size(new FileInfo(files[i]).Length)}</small></a>");
        if (files.Count == 0) list.Append("<p class=dim>Nothing on the Shelf yet. Drop files on the island on your PC and refresh.</p>");
        return """
<!doctype html><html><head><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1"><title>PCC</title>
<style>
body{margin:0;background:#0b0b0c;color:#efede8;font:15px system-ui,sans-serif;padding:18px}
h1{font-size:20px;margin:4px 0 2px}h2{font-size:13px;color:#9a9892;text-transform:uppercase;letter-spacing:.06em;margin:22px 0 8px}
.dim{color:#9a9892}.f{display:flex;justify-content:space-between;gap:10px;background:#1c1c1e;border-radius:14px;padding:13px 14px;margin:6px 0;color:#efede8;text-decoration:none}
.f span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.f small{color:#9a9892;flex:none}
button,label.b{display:block;width:100%;box-sizing:border-box;text-align:center;background:#efede8;color:#0b0b0c;border:0;border-radius:14px;padding:13px;font:600 15px system-ui;margin-top:8px}
textarea{width:100%;box-sizing:border-box;background:#1c1c1e;color:#efede8;border:0;border-radius:14px;padding:12px;font:15px system-ui;min-height:80px}
#msg{margin-top:10px;color:#30d158;min-height:20px}
</style></head><body>
<h1>PCC</h1><div class=dim>Connected to your PC over Wi-Fi.</div>
""" + (RemoteAllowed ? "<a class=f href=remote style='margin-top:14px;background:#efede8;color:#0b0b0c;font-weight:600;justify-content:center'>Use as remote: trackpad and keyboard</a>" : "") + """
<h2>On the Shelf</h2>
""" + list + """
<h2>Send to your PC</h2>
<label class=b>Choose photos or files<input id=pick type=file multiple hidden></label>
<textarea id=t placeholder="Or type some text to copy on your PC"></textarea>
<button id=send>Send text</button>
<div id=msg></div>
<script>
const msg=t=>document.getElementById('msg').textContent=t;
document.getElementById('pick').onchange=async e=>{
  const fs=[...e.target.files];let n=0;
  for(const f of fs){msg('Sending '+f.name+'…');
    const r=await fetch('upload?name='+encodeURIComponent(f.name),{method:'POST',body:f}).catch(()=>null);
    if(r&&r.ok)n++;else{msg('Couldn\'t send '+f.name);return}}
  msg(n+(n==1?' file':' files')+' sent to your PC');e.target.value='';};
document.getElementById('send').onclick=async()=>{const v=document.getElementById('t').value.trim();if(!v)return;
  const r=await fetch('text',{method:'POST',body:v}).catch(()=>null);
  if(r&&r.ok){msg('Copied on your PC');document.getElementById('t').value=''}else msg('Couldn\'t send it');};
</script></body></html>
""";
    }

    /// <summary>The remote: a trackpad, buttons, keyboard and media keys.</summary>
    const string RemotePage = """
<!doctype html><html><head><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no"><title>PCC remote</title>
<style>
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent;user-select:none;-webkit-user-select:none;-webkit-touch-callout:none}
html,body{margin:0;height:100%;background:#0b0b0c;color:#efede8;font:15px system-ui,sans-serif;overflow:hidden;overscroll-behavior:none}
body{display:flex;flex-direction:column;padding:12px;gap:10px}
.top{display:flex;justify-content:space-between;align-items:center}.top b{font-size:17px}#st{font-size:12px;color:#9a9892}#st.on{color:#30d158}
#pad{flex:1;background:#1c1c1e;border-radius:22px;touch-action:none;position:relative;display:flex;align-items:center;justify-content:center;color:#55534f;font-size:13px;text-align:center;padding:20px}
#pad.drag{outline:2px solid #0a84ff}
.row{display:flex;gap:8px}.row button{flex:1}
button{background:#1c1c1e;color:#efede8;border:0;border-radius:14px;padding:14px 0;font:600 15px system-ui;touch-action:manipulation}
button:active,button.held{background:#2c2c2e}button.held{outline:2px solid #0a84ff}
.kbrow{display:flex;gap:8px}.kbrow #kb{flex:1}.kbrow button{padding:0 16px}
#kb{width:100%;background:#1c1c1e;color:#efede8;border:0;border-radius:14px;padding:13px 14px;font:16px system-ui;user-select:text;-webkit-user-select:text}
.icon{font-size:18px}
</style></head><body>
<div class=top><b>Remote</b><span id=st>Connecting…</span></div>
<div id=pad>Move a finger to move the pointer.<br>Tap to click, tap with two fingers to right-click,<br>slide two fingers to scroll.<br>To select or drag: double-tap and slide, hold still then slide,<br>or hold Left while you slide.</div>
<div class=row><button data-b=l>Left</button><button data-b=r>Right</button></div>
<div class=kbrow><input id=kb placeholder="Type here to type on your PC" autocomplete=off autocorrect=off autocapitalize=off spellcheck=false><button id=kbclear>Clear</button></div>
<div class=row><button data-k=esc>Esc</button><button data-k=tab>Tab</button><button data-k=left class=icon>←</button><button data-k=up class=icon>↑</button><button data-k=down class=icon>↓</button><button data-k=right class=icon>→</button></div>
<div class=row><button data-m=prev class=icon>⏮</button><button data-m=play class=icon>⏯</button><button data-m=next class=icon>⏭</button><button data-m=down class=icon>🔉</button><button data-m=up class=icon>🔊</button><button data-m=mute class=icon>🔇</button></div>
<script>
let ws, ready=false;
const st=document.getElementById('st'), pad=document.getElementById('pad'), kb=document.getElementById('kb');
function connect(){
  ws=new WebSocket((location.protocol==='https:'?'wss://':'ws://')+location.host+location.pathname.replace(/remote$/,'live'));
  ws.onopen=()=>{ready=true;st.textContent='Connected';st.className='on'};
  ws.onclose=()=>{ready=false;st.textContent='Reconnecting…';st.className='';setTimeout(connect,1500)};
}
connect();
const send=o=>{if(ready&&ws.readyState===1)ws.send(JSON.stringify(o))};
const buzz=ms=>{try{navigator.vibrate&&navigator.vibrate(ms)}catch(e){}};
// Moves are added up and sent once per frame.
let mx=0,my=0,sx=0,sy=0,queued=false;
function flush(){queued=false;if(mx||my){send({t:'m',dx:mx,dy:my});mx=my=0}if(sx||sy){send({t:'s',dx:sx,dy:sy});sx=sy=0}}
const later=()=>{if(!queued){queued=true;requestAnimationFrame(flush)}};
let touches={}, start=0, moved=0, maxFingers=0, dragging=false, holdTimer=null, lastX=0, lastY=0, lastTap=0, held={l:false,r:false};
function centre(){const v=Object.values(touches);return{x:v.reduce((a,t)=>a+t.x,0)/v.length,y:v.reduce((a,t)=>a+t.y,0)/v.length}}
pad.addEventListener('touchstart',e=>{e.preventDefault();
  for(const t of e.changedTouches)touches[t.identifier]={x:t.clientX,y:t.clientY};
  const n=Object.keys(touches).length;
  if(n===1){start=Date.now();moved=0;maxFingers=1;
    const quick=Date.now()-lastTap<320;
    if(quick&&!held.l){dragging=true;pad.classList.add('drag');send({t:'d',down:true})}   // double-tap and slide
    else if(!held.l)holdTimer=setTimeout(()=>{if(moved<24){dragging=true;pad.classList.add('drag');buzz(25);send({t:'d',down:true})}},400)}
  else{maxFingers=Math.max(maxFingers,n);clearTimeout(holdTimer)}
  const c=centre();lastX=c.x;lastY=c.y;},{passive:false});
pad.addEventListener('touchmove',e=>{e.preventDefault();
  for(const t of e.changedTouches)if(touches[t.identifier])touches[t.identifier]={x:t.clientX,y:t.clientY};
  const c=centre(), dx=c.x-lastX, dy=c.y-lastY; lastX=c.x; lastY=c.y;
  const d=Math.hypot(dx,dy); moved+=d; if(moved>24)clearTimeout(holdTimer);
  if(Object.keys(touches).length>=2){sx+=dx*0.5;sy+=-dy*0.5}
  else{const k=1.4+Math.min(d,30)*0.09;mx+=dx*k;my+=dy*k}
  later();},{passive:false});
function end(e){e.preventDefault();
  for(const t of e.changedTouches)delete touches[t.identifier];
  if(Object.keys(touches).length)return;
  clearTimeout(holdTimer);
  if(dragging){dragging=false;pad.classList.remove('drag');send({t:'d',down:false});lastTap=0;return}
  if(Date.now()-start<250&&moved<14){send({t:'c',b:maxFingers>=2?'r':'l'});buzz(8);lastTap=maxFingers>=2?0:Date.now()}
}
pad.addEventListener('touchend',end,{passive:false});pad.addEventListener('touchcancel',end,{passive:false});
document.addEventListener('contextmenu',e=>e.preventDefault());
// Left and Right are real buttons: pressed while your finger is on them, so you can hold Left and slide on the pad.
document.querySelectorAll('[data-b]').forEach(b=>{const k=b.dataset.b;
  const down=e=>{e.preventDefault();if(held[k])return;held[k]=true;b.classList.add('held');send({t:'d',b:k,down:true});buzz(8)};
  const up=e=>{e.preventDefault();if(!held[k])return;held[k]=false;b.classList.remove('held');send({t:'d',b:k,down:false})};
  b.addEventListener('touchstart',down,{passive:false});b.addEventListener('touchend',up,{passive:false});b.addEventListener('touchcancel',up,{passive:false});
  b.addEventListener('mousedown',down);b.addEventListener('mouseup',up);b.addEventListener('mouseleave',up);});
document.querySelectorAll('[data-k]').forEach(b=>b.onclick=()=>send({t:'key',k:b.dataset.k}));
document.querySelectorAll('[data-m]').forEach(b=>b.onclick=()=>{send({t:'media',k:b.dataset.m});buzz(8)});
// Typing: whatever lands in the box is sent and the box emptied; Backspace and Enter are keys.
// Typing: the box keeps what you typed so you can see it. Each change is sent as the difference:
// Backspaces for what went away, then the new letters (so autocorrect and deleting work too).
let typed='';
kb.addEventListener('input',()=>{const now=kb.value;let i=0;while(i<typed.length&&i<now.length&&typed[i]===now[i])i++;
  for(let n=typed.length-i;n>0;n--)send({t:'key',k:'back'});
  if(now.length>i)send({t:'k',text:now.slice(i)});
  typed=now;});
kb.addEventListener('keydown',e=>{if(e.key==='Backspace'&&!kb.value){send({t:'key',k:'back'});e.preventDefault()}
  else if(e.key==='Enter'){send({t:'key',k:'enter'});kb.value='';typed='';e.preventDefault()}});
document.getElementById('kbclear').onclick=()=>{kb.value='';typed='';kb.focus()};
</script></body></html>
""";

    // ===== The island page =====

    public string Key(string tab) => $"phone{_version}|{_files().Count}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        if (!Sharing)
        {
            w.Empty("Smartphone", "Pass files to your phone", _problem != "" ? _problem : "Same Wi-Fi, a quick scan. No cables, no app.");
            var go = new Button { Content = "Start sharing", Style = (Style)w.FindResource("Chip"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            go.Click += (_, e) => { e.Handled = true; Start(); };
            body.Add(go);
            return;
        }
        var g = new Grid { Margin = new Thickness(6, 6, 6, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Width = 132, Height = 132, Child = Qr(_url) });
        var s = new StackPanel { Margin = new Thickness(16, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(new TextBlock { Text = "Scan with your phone", FontSize = 15, FontWeight = FontWeights.SemiBold });
        s.Children.Add(new TextBlock { Text = "Same Wi-Fi only. Stops by itself after 30 minutes of quiet.", FontSize = 11.5, Foreground = (Brush)w.FindResource("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        int n = _files().Count(File.Exists);
        string counts = (n == 1 ? "1 Shelf file ready" : $"{n} Shelf files ready") + (_received > 0 ? $" · {_received} received" : "");
        if (RemoteAllowed) counts += _remotes > 0 ? " · remote in use" : " · remote ready";
        s.Children.Add(new TextBlock { Text = counts, FontSize = 12, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 8, 0, 0) });
        var stop = new Button { Content = "Stop sharing", Style = (Style)w.FindResource("Chip"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        stop.Click += (_, e) => { e.Handled = true; Stop(); };
        s.Children.Add(stop);
        Grid.SetColumn(s, 1);
        g.Children.Add(s);
        body.Add(g);
    }

    static UIElement Qr(string text)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;
        int size = m.Count, quiet = 4;
        var geo = new GeometryGroup();
        for (int y = quiet; y < size - quiet; y++)
            for (int x = quiet; x < size - quiet; x++)
                if (m[y][x]) geo.Children.Add(new RectangleGeometry(new Rect(x - quiet, y - quiet, 1, 1)));
        geo.Freeze();
        var path = new System.Windows.Shapes.Path { Data = geo, Fill = Brushes.Black, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
        RenderOptions.SetEdgeMode(path, EdgeMode.Aliased);
        return path;
    }
}
