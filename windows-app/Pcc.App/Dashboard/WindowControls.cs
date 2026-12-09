// The dashboard has no Windows title bar, like Electron PCC (titleBarStyle 'hidden' + overlay):
//   - The window keeps its normal resize edges, shadow, snapping and rounded corners; only the
//     caption is removed (WM_NCCALCSIZE).
//   - Minimise / maximise / close are drawn into the page's top-right corner (55 px tall, grey
//     symbols, like Electron's overlay), by a small script injected next to window.pcc.
//   - Anywhere the page marks "-webkit-app-region: drag" (the side rail, the top bar) drags the
//     window; double-click there maximises. The page itself is unchanged.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Pcc.App.Dashboard;

public static class WindowControls
{
    public const string Script = """
        (() => {
          // Settings only the native app has (.native-only) show here.
          const markNative = () => { if (document.documentElement) document.documentElement.dataset.native = '1'; };
          markNative(); document.addEventListener('DOMContentLoaded', markNative);
          const post = (win) => window.chrome.webview.postMessage({ win });
          const INTERACTIVE = 'button,input,select,textarea,a,label,[contenteditable],[role=button]';
          // The page's own drag regions, read the way Electron reads them.
          function region(el) {
            for (let n = el; n && n.nodeType === 1; n = n.parentElement) {
              if (n.matches(INTERACTIVE) || n.closest('#pcc-winctl')) return 'no-drag';
              const r = getComputedStyle(n).getPropertyValue('-webkit-app-region') || getComputedStyle(n).getPropertyValue('app-region');
              if (r === 'drag' || r === 'no-drag') return r;
            }
            return 'none';
          }
          addEventListener('mousedown', (e) => {
            if (e.button !== 0 || e.detail > 1 || region(e.target) !== 'drag') return;
            e.preventDefault();
            post('drag');
          }, true);
          addEventListener('dblclick', (e) => { if (region(e.target) === 'drag') post('max'); }, true);

          const css = `
            #pcc-winctl{position:fixed;top:0;right:0;height:55px;display:flex;z-index:2147483646;-webkit-app-region:no-drag}
            #pcc-winctl button{width:46px;height:100%;border:0;margin:0;padding:0;background:transparent;color:#7A80A0;
              font:10px 'Segoe Fluent Icons','Segoe MDL2 Assets';cursor:default;transition:background .1s,color .1s}
            #pcc-winctl button:hover{background:rgba(255,255,255,.08)}
            #pcc-winctl button:active{background:rgba(255,255,255,.14)}
            #pcc-winctl button.close:hover{background:#c42b1c;color:#fff}
            #pcc-winctl button.close:active{background:#b22a1b;color:#fff}
            #pcc-wintop{position:fixed;top:0;left:0;right:138px;height:4px;cursor:ns-resize;z-index:2147483646}
            #pcc-wintop.max{display:none}`;
          function build() {
            if (document.getElementById('pcc-winctl')) return;
            const style = document.createElement('style'); style.textContent = css; document.head.appendChild(style);
            const bar = document.createElement('div'); bar.id = 'pcc-winctl';
            bar.innerHTML = '<button class="min" title="Minimise"></button><button class="max" title="Maximise"></button><button class="close" title="Close"></button>';
            bar.querySelector('.min').onclick = () => post('min');
            bar.querySelector('.max').onclick = () => post('max');
            bar.querySelector('.close').onclick = () => post('close');
            const top = document.createElement('div'); top.id = 'pcc-wintop';
            top.addEventListener('mousedown', (e) => { if (e.button === 0) { e.preventDefault(); e.stopPropagation(); post('resize-top'); } }, true);
            document.body.append(top, bar);
          }
          if (document.readyState === 'loading') addEventListener('DOMContentLoaded', build); else build();
          window.chrome.webview.addEventListener('message', (e) => {
            const s = e.data && e.data.winState;
            if (!s) return;
            build();
            const b = document.querySelector('#pcc-winctl .max');
            b.textContent = s.max ? '' : '';
            b.title = s.max ? 'Restore' : 'Maximise';
            document.getElementById('pcc-wintop').classList.toggle('max', !!s.max);
          });
        })();
        """;

    const int WM_NCCALCSIZE = 0x0083, WM_NCLBUTTONDOWN = 0x00A1, HTCAPTION = 2, HTTOP = 12;
    const int SM_CYSIZEFRAME = 33, SM_CXPADDEDBORDER = 92;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct NCCALCSIZE_PARAMS { public RECT r0, r1, r2; public IntPtr pos; }
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    /// <summary>Removes the caption but keeps the frame (resize edges, shadow, snap).</summary>
    public static void Attach(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(hwnd).AddHook(Hook);
        int dark = 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));   // dark frame edge on Windows 11
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0020 | 0x0002 | 0x0001 | 0x0004 | 0x0010);   // FRAMECHANGED, keep place
    }

    public static void SetDark(Window window, bool dark)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int v = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int));
    }

    static IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != WM_NCCALCSIZE || w == IntPtr.Zero) return IntPtr.Zero;
        var before = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(l);
        int top = before.r0.Top;
        DefWindowProc(hwnd, msg, w, l);                      // the normal frame on the sides and bottom
        var p = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(l);
        p.r0.Top = top;                                       // no caption, no top border
        if (IsZoomed(hwnd))
        {
            // A maximised window hangs its frame off the screen; keep the page on it.
            uint dpi = GetDpiForWindow(hwnd);
            p.r0.Top += GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
        }
        Marshal.StructureToPtr(p, l, false);
        handled = true;
        return IntPtr.Zero;
    }

    /// <summary>A request from the page's buttons or drag areas.</summary>
    public static void Handle(Window window, string what)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        switch (what)
        {
            case "drag": ReleaseCapture(); SendMessage(hwnd, WM_NCLBUTTONDOWN, HTCAPTION, IntPtr.Zero); break;
            case "resize-top": ReleaseCapture(); SendMessage(hwnd, WM_NCLBUTTONDOWN, HTTOP, IntPtr.Zero); break;
            case "min": window.WindowState = WindowState.Minimized; break;
            case "max": window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
            case "close": window.Close(); break;
        }
    }
}
