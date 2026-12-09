// Export, import and backups (Settings > Data): the file work is in Pcc.Core.Data.BackupService;
// this adds Windows' save/open dialogs and the backups folder.
using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Pcc.Core;
using Pcc.Core.Data;

namespace Pcc.App;

public sealed class DataFeatures
{
    public BackupService Backups { get; }

    public DataFeatures(AppPaths paths, SettingsStore config, Log log, Bridge bridge, Func<string> hotkey, Action<string> setHotkey, Func<System.Windows.Window?> owner)
    {
        Backups = new BackupService(paths, config, log, Host.Version, hotkey, setHotkey);
        string Documents() => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        bridge.Handle("exportData", async a =>
        {
            var dlg = new SaveFileDialog
            {
                Title = "Export PCC data", InitialDirectory = Documents(),
                FileName = $"pcc-export-{BackupService.Stamp(DateTime.Now)[..10]}.json", Filter = "PCC backup|*.json",
            };
            if (dlg.ShowDialog(owner()) != true) return new { ok = false, canceled = true };
            return await Backups.Export(Bridge.Obj(a, 0), dlg.FileName);
        });
        bridge.Handle("backupData", async a => await Backups.Backup(Bridge.Obj(a, 0), Bridge.Str(a, 1)));
        bridge.Handle("openBackupsFolder", _ =>
        {
            Directory.CreateDirectory(paths.Backups);
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{paths.Backups}\"") { UseShellExecute = true }); return new { ok = true }; }
            catch (Exception ex) { return (object)new { ok = false, error = ex.Message }; }
        });
        bridge.Handle("pickImportFile", _ =>
        {
            var dlg = new OpenFileDialog { Title = "Import PCC data", InitialDirectory = Documents(), Filter = "PCC backup|*.json" };
            if (dlg.ShowDialog(owner()) != true) return new { ok = false, canceled = true };
            return Backups.Pick(dlg.FileName);
        });
        bridge.Handle("applyImport", _ => Backups.Apply());
    }
}
