// What every window.pcc call answers until its feature is built natively. Each answer has the
// same shape as Electron PCC's, so the dashboard behaves as if the feature were simply empty or
// off (no data, not connected) instead of breaking. Shapes from Electron's handlers (main.js,
// sync.js, messaging.js, feedback.js, campus.js, island.js, desktop.js, performance.js).
using Pcc.Core;

namespace Pcc.App;

public static class Defaults
{
    public static void Register(Bridge b)
    {
        // filled in from the API map (see Register calls below)
        DefaultsTable.Apply(b);
    }
}
