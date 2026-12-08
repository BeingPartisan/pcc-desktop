// "Start PCC with Windows": a line in the current user's Run list (no admin needed), which
// starts PCC quietly in the tray (--hidden). A development copy uses its own line name, so
// testing never changes the real one.
using System;
using Microsoft.Win32;

namespace Pcc.App.Platform;

public sealed class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly string _name, _command;

    public Autostart(string name, string exePath, string extraArgs = "")
    {
        _name = name;
        _command = $"\"{exePath}\" --hidden{(extraArgs == "" ? "" : " " + extraArgs)}";
    }

    public bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(_name) is string; }
    }

    public void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (on) k.SetValue(_name, _command);
        else if (k.GetValue(_name) != null) k.DeleteValue(_name);
    }
}
