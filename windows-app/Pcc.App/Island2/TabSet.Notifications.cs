using System.Collections.Generic;
namespace Pcc.App.Island2;
static partial class TabSet
{
    // Notifications, Files (Shelf) and Clipboard.
    static void Notifications(Kit k, IslandFeed f, List<Tab> list)
    {
        list.Add(new Placeholder(k, f, Panel.Notifications, 232, "Notifications"));
        list.Add(new Placeholder(k, f, Panel.Shelf, 156, "Files"));
        list.Add(new Placeholder(k, f, Panel.Clipboard, 196, "Clipboard"));
    }
}
