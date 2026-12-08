// Only one PCC per data folder. Starting PCC again (from the Start menu, a shortcut, the
// installer) doesn't open a second copy: it asks the running one to show its window and quits.
// A development copy with its own --data folder has its own key, so it can run beside the real one.
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace Pcc.App.Platform;

public sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly string _pipe;
    readonly CancellationTokenSource _stop = new();
    public bool IsFirst { get; }

    /// <summary>Raised (on a background thread) when another start asks this copy to show itself.</summary>
    public event Action<string>? Asked;

    public SingleInstance(string key)
    {
        _pipe = "PCC-" + key;
        _mutex = new Mutex(true, @"Local\PCC-" + key, out bool first);
        IsFirst = first;
        if (first) _ = Listen();
    }

    /// <summary>From a second start: pass the message to the running copy.</summary>
    public bool Tell(string message)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", _pipe, PipeDirection.Out);
            c.Connect(2000);
            using var w = new StreamWriter(c);
            w.WriteLine(message);
            return true;
        }
        catch { return false; }
    }

    async Task Listen()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var s = new NamedPipeServerStream(_pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await s.WaitForConnectionAsync(_stop.Token);
                using var r = new StreamReader(s);
                var line = await r.ReadLineAsync(_stop.Token);
                Asked?.Invoke(line ?? "show");
            }
            catch (OperationCanceledException) { return; }
            catch { await Task.Delay(500); }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (IsFirst) { try { _mutex.ReleaseMutex(); } catch { } }
        _mutex.Dispose();
    }
}
