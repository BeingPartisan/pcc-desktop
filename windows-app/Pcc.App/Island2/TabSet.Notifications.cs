using System.Collections.Generic;
namespace Pcc.App.Island2;
static partial class TabSet
{
    // Notifications, Files (Shelf) and Clipboard.
    static void Notifications(Kit k, IslandFeed f, List<Tab> list)
    {
        list.Add(new NotificationsTab(k, f));
        list.Add(new ShelfTab(k, f));
        list.Add(new ClipboardTab(k, f));
    }
}
