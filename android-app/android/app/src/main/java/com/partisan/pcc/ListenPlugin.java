package com.partisan.pcc;

import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

/**
 * Listening in the background (window.Capacitor.Plugins.Listen):
 *   state() -> { on, running, batteryFree, maker }
 *   setOn({ on })      the More › Notifications switch (and the welcome screen)
 *   askBattery()       Android's "let PCC run in the background" question (no battery optimisation)
 *   openAppSettings()  the phone's own page for PCC, where Realme/OPPO/Xiaomi hide "auto launch"
 *                      and "allow background activity"
 */
@CapacitorPlugin(name = "Listen")
public class ListenPlugin extends Plugin {

    @PluginMethod
    public void state(PluginCall call) {
        Context ctx = getContext();
        JSObject r = new JSObject();
        r.put("on", ListenService.listenOn(ctx));
        r.put("running", ListenService.isRunning());
        r.put("batteryFree", ListenService.batteryFree(ctx));
        r.put("maker", Build.MANUFACTURER == null ? "" : Build.MANUFACTURER.toLowerCase());
        call.resolve(r);
    }

    @PluginMethod
    public void setOn(PluginCall call) {
        ListenService.setListenOn(getContext(), call.getBoolean("on", true));
        state(call);
    }

    /** Send to phone: the files channel and the sync key (from sync.js), so files arrive with the app closed. */
    @PluginMethod
    public void setFiles(PluginCall call) {
        String before = FileInbox.topic(getContext());
        FileInbox.setChannel(getContext(), call.getString("topic", ""), call.getString("key", ""));
        if (!before.equals(FileInbox.topic(getContext()))) ListenService.channelsChanged();
        call.resolve();
    }

    @PluginMethod
    public void askBattery(PluginCall call) {
        Context ctx = getContext();
        if (ListenService.batteryFree(ctx)) { call.resolve(); return; }
        try {
            Intent i = new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:" + ctx.getPackageName()));
            i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            ctx.startActivity(i);
        } catch (Exception e) {
            try { ctx.startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); } catch (Exception ignored) { }
        }
        call.resolve();
    }

    @PluginMethod
    public void openAppSettings(PluginCall call) {
        Context ctx = getContext();
        // Realme / OPPO (ColorOS) keep "auto launch" in their own security app; try that first.
        String[][] tries = {
                {"com.coloros.safecenter", "com.coloros.safecenter.startupapp.StartupAppListActivity"},
                {"com.oplus.safecenter", "com.oplus.safecenter.startupapp.StartupAppListActivity"},
                {"com.coloros.safecenter", "com.coloros.safecenter.permission.startup.StartupAppListActivity"},
        };
        boolean opened = false;
        if (call.getBoolean("autoLaunch", false)) {
            for (String[] t : tries) {
                try {
                    ctx.startActivity(new Intent().setComponent(new ComponentName(t[0], t[1])).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                    opened = true;
                    break;
                } catch (Exception ignored) { }
            }
        }
        if (!opened) {
            try {
                ctx.startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + ctx.getPackageName())).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
            } catch (Exception ignored) { }
        }
        JSObject r = new JSObject();
        r.put("autoLaunchPage", opened);
        call.resolve(r);
    }
}
