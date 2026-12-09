// A tab the island draws from a feature module (Shelf, Clipboard, Launcher, Web, ...).
// The module builds the page into the island's scrolling page area; Key says when to rebuild it.
using System;
using System.Windows.Controls;

namespace Pcc.App.Island;

public interface IIslandTab
{
    /// <summary>The tab ids this module draws ("launcher", ...).</summary>
    string[] Tabs { get; }
    /// <summary>Changes whenever the page should be drawn again.</summary>
    string Key(string tab);
    void Build(string tab, IslandWindow w, UIElementCollection body);
    /// <summary>Something on its pages changed.</summary>
    event Action? Changed;
}
