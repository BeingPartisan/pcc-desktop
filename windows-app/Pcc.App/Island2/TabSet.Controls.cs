using System.Collections.Generic;
namespace Pcc.App.Island2;
static partial class TabSet
{
    // Today (Widgets), Controls, Launcher and Tiles.
    static void Controls(Kit k, IslandFeed f, List<Tab> list)
    {
        list.Add(new Placeholder(k, f, Panel.Widgets, 192, "Today"));
        list.Add(new Placeholder(k, f, Panel.Controls, 204, "Controls"));
        list.Add(new Placeholder(k, f, Panel.Launcher, 160, "Launcher"));
    }
}
