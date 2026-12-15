// Drag and drop for the new island's own window (it isn't WPF, so it talks to Windows' OLE directly):
// files dragged onto the island (to the Shelf, or apps to the Launcher), and files dragged out of it
// (Shelf items, screenshots). Everything here runs on the island's thread, which is STA.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Pcc.App.Island2;

[ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IOleDropTarget
{
    [PreserveSig] int DragEnter(IDataObject data, int keys, long pt, ref int effect);
    [PreserveSig] int DragOver(int keys, long pt, ref int effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop(IDataObject data, int keys, long pt, ref int effect);
}

[ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IOleDropSource
{
    [PreserveSig] int QueryContinueDrag(int escapePressed, int keys);
    [PreserveSig] int GiveFeedback(int effect);
}

/// <summary>What the island does with a drag: (files, screen x, screen y). Enter returns whether it takes files.</summary>
interface IDropSink
{
    bool DragEnter(string[] files, int x, int y);
    void DragOver(int x, int y);
    void DragLeave();
    void Drop(string[] files, int x, int y);
}

static class OleDrag
{
    const int DROPEFFECT_NONE = 0, DROPEFFECT_COPY = 1, S_OK = 0;
    const int DRAGDROP_S_DROP = 0x00040100, DRAGDROP_S_CANCEL = 0x00040101, DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;
    const int MK_LBUTTON = 1;

    [DllImport("ole32.dll")] static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] static extern int RegisterDragDrop(IntPtr hwnd, IOleDropTarget target);
    [DllImport("ole32.dll")] static extern int RevokeDragDrop(IntPtr hwnd);
    [DllImport("ole32.dll")] static extern int DoDragDrop(IDataObject data, IOleDropSource source, int okEffects, out int effect);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int DragQueryFileW(IntPtr drop, uint i, char[]? buf, int len);

    /// <summary>Lets files be dropped on this window (call once, on the window's thread).</summary>
    public static string Register(IntPtr hwnd, IDropSink sink)
    {
        int a = OleInitialize(IntPtr.Zero);
        int b = RegisterDragDrop(hwnd, new Target(sink));
        return b == S_OK ? "" : $"OleInitialize 0x{a:X8}, RegisterDragDrop 0x{b:X8}";
    }

    public static void Revoke(IntPtr hwnd) { try { RevokeDragDrop(hwnd); } catch { } }

    /// <summary>Drags files out of the island (blocks until they're dropped or the drag is cancelled).</summary>
    public static bool DragOut(params string[] paths)
    {
        var data = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, paths);
        int r = DoDragDrop(data, new Source(), DROPEFFECT_COPY, out int eff);
        return r == DRAGDROP_S_DROP && eff != DROPEFFECT_NONE;
    }

    static string[] Files(IDataObject data)
    {
        var fmt = new FORMATETC { cfFormat = 15 /* CF_HDROP */, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
        try
        {
            if (data.QueryGetData(ref fmt) != S_OK) return [];
            data.GetData(ref fmt, out var med);
            try
            {
                var list = new List<string>();
                int n = DragQueryFileW(med.unionmember, 0xFFFFFFFF, null, 0);
                for (uint i = 0; i < n; i++)
                {
                    int len = DragQueryFileW(med.unionmember, i, null, 0);
                    var buf = new char[len + 1];
                    DragQueryFileW(med.unionmember, i, buf, buf.Length);
                    list.Add(new string(buf, 0, len));
                }
                return list.ToArray();
            }
            finally { ReleaseStgMedium(ref med); }
        }
        catch { return []; }
    }

    static (int X, int Y) Pt(long pt) => ((int)(pt & 0xFFFFFFFF), (int)(pt >> 32));

    sealed class Target(IDropSink sink) : IOleDropTarget
    {
        string[] _files = [];
        bool _ok;
        public int DragEnter(IDataObject data, int keys, long pt, ref int effect)
        {
            _files = Files(data);
            var (x, y) = Pt(pt);
            _ok = _files.Length > 0 && sink.DragEnter(_files, x, y);
            effect = _ok ? DROPEFFECT_COPY : DROPEFFECT_NONE;
            return S_OK;
        }
        public int DragOver(int keys, long pt, ref int effect)
        {
            var (x, y) = Pt(pt);
            if (_ok) sink.DragOver(x, y);
            effect = _ok ? DROPEFFECT_COPY : DROPEFFECT_NONE;
            return S_OK;
        }
        public int DragLeave() { if (_ok) sink.DragLeave(); _ok = false; return S_OK; }
        public int Drop(IDataObject data, int keys, long pt, ref int effect)
        {
            var (x, y) = Pt(pt);
            var files = _files.Length > 0 ? _files : Files(data);
            if (_ok && files.Length > 0) sink.Drop(files, x, y);
            effect = _ok ? DROPEFFECT_COPY : DROPEFFECT_NONE;
            _ok = false;
            return S_OK;
        }
    }

    sealed class Source : IOleDropSource
    {
        public int QueryContinueDrag(int escapePressed, int keys) =>
            escapePressed != 0 ? DRAGDROP_S_CANCEL : (keys & MK_LBUTTON) == 0 ? DRAGDROP_S_DROP : S_OK;
        public int GiveFeedback(int effect) => DRAGDROP_S_USEDEFAULTCURSORS;
    }
}
