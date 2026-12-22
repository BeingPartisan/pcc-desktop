// Which tabs the new island has. Each group lives in its own file (TabSet.*.cs) so they can be
// built separately; a group not done yet shows placeholders at the island's heights.
using System.Collections.Generic;
using SkiaSharp;

namespace Pcc.App.Island2;

static partial class TabSet
{
    public static IEnumerable<Tab> Make(Kit k, IslandFeed f)
    {
        var list = new List<Tab>();
        Notifications(k, f, list);
        Controls(k, f, list);
        Web(k, f, list);
        return list;
    }

    sealed class Placeholder(Kit k, IslandFeed f, Panel id, float height, string name) : Tab(k, f)
    {
        public override Panel Id => id;
        public override float Height => height;
        public override void Draw(SKCanvas c, SKRect r, float a)
        {
            K.Text(c, name, r.MidX, r.MidY + 4, SKTextAlign.Center, K.Title, Kit.T(240, a));
            K.Text(c, "Being rebuilt", r.MidX, r.MidY + 22, SKTextAlign.Center, K.Caption, Kit.T(128, a));
        }
    }
}
