using System.Collections.Generic;
namespace Pcc.App.Island2;
static partial class TabSet
{
    // Today (Widgets), Controls and Launcher. Tiles isn't added: PCC has nothing that pushes tiles.
    static void Controls(Kit k, IslandFeed f, List<Tab> list)
    {
        list.Add(new TodayTab(k, f));
        list.Add(new ControlsTab(k, f));
        list.Add(new LauncherTab(k, f));
    }
}
