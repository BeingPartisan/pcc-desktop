// The safe answer for each of window.pcc's 83 names while it isn't built natively yet.
// "Safe" means: the same shape the dashboard reads from Electron PCC, saying "nothing here /
// not connected / not set up", so every page loads and nothing throws. See Bridge.Default.
using System;
using Pcc.Core;

namespace Pcc.App;

public static class DefaultsTable
{
    public static void Apply(Bridge b)
    {
        var no = new { ok = false, error = "This part of PCC isn't ready in the new version yet." };

        // App
        b.Default("getAppVersion", Host.Version);
        b.Default("isDevDevice", false);
        b.Default("getSystemInfo", () => null);
        b.Default("showNotification", new { ok = false, reason = "Notifications not supported on this system" });
        b.Default("getAutostartStatus", new { supported = false, enabled = false });
        b.Default("setAutostart", new { supported = false, enabled = false });
        b.Default("getHotkey", Host.DefaultHotkey);
        b.Default("setHotkey", no);
        b.Default("getLogHistory", Array.Empty<object>());
        b.Default("islandSnooze", new { snoozed = false });

        // Updates
        b.Default("checkForUpdates", new { ok = false });
        b.Default("getUpdateStatus", () => null);
        b.Default("updateDownload", new { ok = false });
        b.Default("updateInstall", new { ok = false });

        // Data and backups
        b.Default("exportData", no);
        b.Default("backupData", no);
        b.Default("openBackupsFolder", no);
        b.Default("pickImportFile", no);
        b.Default("applyImport", no);

        // Launcher and games
        b.Default("pickAppFile", () => null);
        b.Default("launchItem", no);
        b.Default("getGamesConfig", new { gamesDir = "" });
        b.Default("pickGamesFolder", () => null);
        b.Default("scanGames", Array.Empty<object>());
        b.Default("launchGame", no);

        // Mail
        b.Default("getMailConfig", new { email = "", imapHost = "imap.gmail.com", allowedSenders = Array.Empty<string>(), daysBack = 14, hasPassword = false, legacyImportantSenders = Array.Empty<string>() });
        b.Default("setMailConfig", no);
        b.Default("testMailLogin", no);
        b.Default("scanEmail", new { error = "Mail is not set up. Add your email and app password in Settings.", notConfigured = true, messages = Array.Empty<object>() });
        b.Default("clearLegacyMailSenders", new { ok = true });

        // Look
        b.Default("getSystemAccent", () => null);
        b.Default("setThemeSource", () => null);
        b.Default("setAppName", () => null);
        b.Default("getCustomImage", () => null);
        b.Default("pickCustomImage", () => null);
        b.Default("removeCustomImage", new { ok = true });
        b.Default("getWindowsWallpaper", () => null);

        // Sounds
        b.Default("pickSoundFile", () => null);
        b.Default("soundFileUrl", () => null);
        b.Default("removeSoundFile", new { ok = true });

        // Messages and feedback
        b.Default("messagesConfigure", new { ok = true, canBroadcast = false });
        b.Default("messagesSend", no);
        b.Default("messagesBroadcast", no);
        b.Default("messagesRead", new { ok = true });
        b.Default("feedbackSend", no);
        b.Default("feedbackStatus", new { pending = 0, developer = false });
        b.Default("feedbackList", Array.Empty<object>());
        b.Default("feedbackMark", new { ok = true });
        b.Default("fetchQuotes", new { ok = false, error = "Quotes aren't ready in the new version yet." });

        // Uni documents
        b.Default("exportEvaluationDocx", no);
        b.Default("openExportedFile", no);
        b.Default("importWordTables", no);

        // Sync
        string deviceId = Guid.NewGuid().ToString();
        b.Default("syncStatus", () => new { paired = false, deviceId, deviceName = Environment.MachineName, devices = Array.Empty<object>(), profileId = "", readTopic = "" });
        b.Default("syncStart", new { ok = false });
        b.Default("syncSend", new { ok = false });
        b.Default("syncShowCode", () => null);
        b.Default("syncQr", () => null);
        b.Default("syncCreate", no);
        b.Default("syncJoin", no);
        b.Default("syncLeave", new { ok = true });
        b.Default("syncRename", new { ok = true });

        // Performance, island, Desktop mode
        b.Default("perfConfigure", new { savingForBattery = false, chosen = "balanced" });
        b.Default("perfUsage", Array.Empty<object>());
        b.Default("islandConfigure", new { ok = true });
        b.Default("islandState", () => null);
        b.Default("islandCelebrate", () => null);
        b.Default("desktopConfigure", new { ok = true });
        b.Default("desktopEdit", new { ok = false });
        b.Default("desktopState", () => null);

        // Digiicampus
        b.Default("campusStatus", new { connected = false, expiresAt = (object?)null, syncedAt = (object?)null });
        b.Default("campusData", () => null);
        b.Default("campusConnect", no);
        b.Default("campusSync", no);
        b.Default("campusDisconnect", new { ok = true });
    }
}
