// A feature module behind one or more island tabs (Shelf, Clipboard, Launcher, Web, ...).
using System;

namespace Pcc.App.Island;

public interface IIslandTab
{
    /// <summary>The tab ids this module draws ("launcher", ...).</summary>
    string[] Tabs { get; }
    /// <summary>Something on its pages changed.</summary>
    event Action? Changed;
}
