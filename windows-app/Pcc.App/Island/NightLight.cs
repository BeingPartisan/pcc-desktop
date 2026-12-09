// Night light, switched the way Windows' own Settings app does it (NotchPixel does the same):
// Windows lists the component behind each setting under HKLM\SOFTWARE\Microsoft\SystemSettings\SettingId;
// its GetSetting() hands back an on/off setting item with a "Value" we can read and set.
// The registry blob older tricks edit isn't used by newer Windows builds, so this is the reliable way.
// It runs in a helper copy of PCC (PCC.exe --nightlight serve) that stays running while PCC does:
// Windows undoes the change when the process that made it exits. A problem in that Windows component
// can never take the island down with it; the helper quits when PCC closes its input.
using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Foundation;
using WinRT;

namespace Pcc.App.Island;

static class NightLight
{
    const string SettingId = "SystemSettings_Display_BlueLight_ManualToggleQuickAction";
    static readonly Guid ISettingItem = new("40C037CC-D8BF-489E-8697-D66BAA3221BF");
    // ISettingItem's slots (after IUnknown + IInspectable): 7 type, 9 enabled, 10 applicable, 12 updating, 13 get value, 14 set value.
    const int SlotType = 7, SlotEnabled = 9, SlotApplicable = 10, SlotUpdating = 12, SlotGet = 13, SlotSet = 14;

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);

    // ===== In the island: ask the helper =====

    static Process? _helper;
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>On, off, or null when Windows won't say (then the tile opens Settings instead).</summary>
    public static Task<bool?> GetAsync() => Ask("get");

    /// <summary>Switches it; returns the new state (null when it didn't work).</summary>
    public static Task<bool?> SetAsync(bool on) => Ask(on ? "on" : "off");

    static async Task<bool?> Ask(string what)
    {
        await Gate.WaitAsync();
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (_helper == null || _helper.HasExited)
                    {
                        var exe = Environment.ProcessPath;
                        if (exe == null) return null;
                        _helper = Process.Start(new ProcessStartInfo(exe, "--nightlight serve")
                            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true });
                        if (_helper == null) return null;
                    }
                    await _helper.StandardInput.WriteLineAsync(what);
                    await _helper.StandardInput.FlushAsync();
                    var read = _helper.StandardOutput.ReadLineAsync();
                    if (await Task.WhenAny(read, Task.Delay(8000)) != read) { Stop(); return null; }
                    return (await read)?.Trim() switch { "on" => true, "off" => false, _ => null };
                }
                catch { Stop(); }
            }
            return null;
        }
        finally { Gate.Release(); }
    }

    /// <summary>Ends the helper (PCC quitting).</summary>
    public static void Stop()
    {
        try { _helper?.StandardInput.Close(); } catch { }
        try { if (_helper is { HasExited: false }) _helper.WaitForExit(1000); } catch { }
        try { if (_helper is { HasExited: false }) _helper.Kill(); } catch { }
        _helper = null;
    }

    // ===== In the helper process =====

    /// <summary>PCC.exe --nightlight serve: reads get / on / off lines, answers on / off / unknown, until its input closes.</summary>
    public static int Helper(string mode)
    {
        // Everything happens on a free-threaded (MTA) worker, which keeps the setting item for the helper's life.
        // The main thread only waits with Join, which keeps handling the messages the Windows component sends it.
        var worker = new Thread(() =>
        {
            IntPtr item = IntPtr.Zero;
            string Answer(string cmd)
            {
                bool? r = null;
                try
                {
                    if (item == IntPtr.Zero) item = Open();
                    if (item != IntPtr.Zero) r = Run(item, cmd);
                }
                catch { r = null; }
                return r == null ? "unknown" : r.Value ? "on" : "off";
            }
            try
            {
                if (mode != "serve") { Console.Out.WriteLine(Answer(mode)); Console.Out.Flush(); return; }
                string? line;
                while ((line = Console.In.ReadLine()) != null)
                {
                    line = new string(line.Where(char.IsAsciiLetterLower).ToArray());   // ignores a byte-order mark or stray spaces
                    if (line is not ("get" or "on" or "off")) continue;
                    Console.Out.WriteLine(Answer(line));
                    Console.Out.Flush();
                }
            }
            finally { if (item != IntPtr.Zero) Marshal.Release(item); }
        });
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
        worker.Join();
        return 0;
    }

    static unsafe bool? Run(IntPtr item, string what)
    {
        {
            // Wait (up to 4 s) for it to be ready.
            var start = Environment.TickCount64;
            while (!(Flag(item, SlotEnabled) && Flag(item, SlotApplicable)) || Flag(item, SlotUpdating))
            {
                if (Environment.TickCount64 - start > 4000) return null;
                Thread.Sleep(100);
            }
            if (what is "on" or "off")
            {
                bool want = what == "on";
                WithString("Value", name =>
                {
                    IntPtr value = MarshalInspectable<object>.FromManaged(PropertyValue.CreateBoolean(want));
                    try { ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)Slot(item, SlotSet))(item, name, value); }
                    finally { Marshal.Release(value); }
                });
                // Give Windows a moment, then read it back.
                for (int i = 0; i < 20; i++) { if (Get(item) == want) return want; Thread.Sleep(100); }
            }
            return Get(item);
        }
    }

    static unsafe bool? Get(IntPtr item)
    {
        bool? v = null;
        WithString("Value", name =>
        {
            IntPtr result = IntPtr.Zero;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(item, SlotGet))(item, name, &result) < 0 || result == IntPtr.Zero) return;
            try { v = MarshalInspectable<object>.FromAbi(result) as bool?; }
            finally { Marshal.Release(result); }
        });
        return v;
    }

    static unsafe IntPtr Open()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\SystemSettings\SettingId\" + SettingId);
        // Only ever a component from Windows' own System32 folder.
        if (key?.GetValue("DllPath") is not string dll || !string.Equals(Path.GetDirectoryName(dll), Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
        if (!NativeLibrary.TryGetExport(NativeLibrary.Load(dll), "GetSetting", out var getSetting)) return IntPtr.Zero;
        IntPtr unk = IntPtr.Zero;
        int hr = 0;
        WithString(SettingId, id => { IntPtr u; hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, uint, int>)getSetting)(id, &u, 0); unk = u; });
        if (hr < 0 || unk == IntPtr.Zero) return IntPtr.Zero;
        var iid = ISettingItem;
        int qi = Marshal.QueryInterface(unk, in iid, out var item);
        Marshal.Release(unk);
        if (qi < 0) return IntPtr.Zero;
        int type = 0;
        if (((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(item, SlotType))(item, &type) < 0 || type != 3 /* on/off */)
        {
            Marshal.Release(item);
            return IntPtr.Zero;
        }
        return item;
    }

    static unsafe IntPtr Slot(IntPtr obj, int index) => *(IntPtr*)(*(IntPtr*)obj + index * IntPtr.Size);

    static unsafe bool Flag(IntPtr item, int slot)
    {
        byte b = 0;
        return ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(item, slot))(item, &b) >= 0 && b != 0;
    }

    static void WithString(string s, Action<IntPtr> use)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(s, s.Length, out var h));
        try { use(h); } finally { WindowsDeleteString(h); }
    }
}
