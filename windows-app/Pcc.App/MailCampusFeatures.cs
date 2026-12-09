// Mail (Inbox page) and Digiicampus: the work is in Pcc.Core.Mail / Pcc.Core.Campus; this connects
// it to the dashboard's window.pcc calls and keeps their secrets encrypted by Windows.
using System;
using Pcc.App.Platform;
using Pcc.Core;
using Pcc.Core.Campus;
using Pcc.Core.Mail;

namespace Pcc.App;

public sealed class MailCampusFeatures
{
    public MailService Mail { get; }
    public CampusService Campus { get; }

    public MailCampusFeatures(AppPaths paths, SettingsStore config, Log log, Bridge bridge, Func<System.Windows.Window?> owner)
    {
        var password = new Secrets.FileSecret(paths.File("mail-password.dpapi"), "PCC mail app password");
        Mail = new MailService(config, log, password.Load, password.Save, ImapMailbox.Open);

        var token = new Secrets.FileSecret(paths.File("campus-token.dpapi"), "PCC Digiicampus sign-in");
        Campus = new CampusService(log, paths.File("pcc-campus.json"), token.Load, token.Save);

        bridge.Handle("getMailConfig", _ => Mail.GetConfig());
        bridge.Handle("setMailConfig", a => Mail.SetConfig(Bridge.Obj(a, 0)));
        bridge.Handle("testMailLogin", async _ => await Mail.TestLogin());
        bridge.Handle("scanEmail", async a => await Mail.Scan(a.Length > 0 ? a[0] : null));
        bridge.Handle("clearLegacyMailSenders", _ => Mail.ClearLegacySenders());

        bridge.Handle("campusStatus", _ => Campus.Status());
        bridge.Handle("campusData", _ => Campus.ReadCache());
        bridge.Handle("campusSync", async a => await Campus.Sync(Bridge.Obj(a, 0)));
        bridge.Handle("campusConnect", async _ => await CampusSignIn.Connect(paths, Campus, log, owner()));
        bridge.Handle("campusDisconnect", _ =>
        {
            var r = Campus.Disconnect();
            CampusSignIn.ClearProfile(paths, log);
            return r;
        });
    }
}
