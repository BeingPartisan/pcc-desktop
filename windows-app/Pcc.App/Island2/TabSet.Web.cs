using System.Collections.Generic;
namespace Pcc.App.Island2;
static partial class TabSet
{
    // Web, Chat (PCC's Messages), Mail, Agents, Phone (Deck) and Call. Each is shown when PCC's setting has it on.
    static void Web(Kit k, IslandFeed f, List<Tab> list)
    {
        list.Add(new WebTab(k, f));
        list.Add(new ChatTab(k, f));
        list.Add(new MailTab(k, f));
        list.Add(new AgentsTab(k, f));
        list.Add(new PhoneTab(k, f));
        list.Add(new CallTab(k, f));
    }
}
