package com.partisan.pcc;

import android.content.Context;
import android.content.SharedPreferences;

import androidx.work.Constraints;
import androidx.work.ExistingPeriodicWorkPolicy;
import androidx.work.NetworkType;
import androidx.work.PeriodicWorkRequest;
import androidx.work.WorkManager;

import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

import org.json.JSONObject;

import java.util.concurrent.TimeUnit;

/**
 * Messages for the app's pages (window.Capacitor.Plugins.Messages):
 *   setChannels({ channels: [{ topic, name, muted }], deviceId, profileId, readTopic, settings, since })
 *       keeps MessagesWorker's list and your notification settings up to date, and makes
 *       sure it runs (about every 15 minutes, when there's a network) while there are channels
 *   showMessage({ id, from, channel, text, topic, nudge, quiet })   a message notification (the app in the background)
 *   clearChannel({ topic })   takes away a chat's notifications (you read it, here or elsewhere)
 *   readMarks() -> { marks }  how far you'd read each chat elsewhere, as the background check last saw it
 */
@CapacitorPlugin(name = "Messages")
public class MessagesPlugin extends Plugin {
    private static final String WORK = "pcc-messages-check";

    @PluginMethod
    public void setChannels(PluginCall call) {
        Context ctx = getContext();
        JSArray channels = call.getArray("channels", new JSArray());
        // Passed as text: a plain JS number can arrive in a form getLong() refuses.
        long since = 0;
        try { since = (long) Double.parseDouble(String.valueOf(call.getData().opt("since"))); } catch (Exception ignored) { }
        JSObject settings = call.getObject("settings", new JSObject());
        SharedPreferences prefs = ctx.getSharedPreferences(MessagesWorker.PREFS, Context.MODE_PRIVATE);
        prefs.edit()
                .putString("channels", channels.toString())
                .putString("device", call.getString("deviceId", ""))
                .putString("profile", call.getString("profileId", ""))
                .putString("readTopic", call.getString("readTopic", ""))
                .putString("settings", settings.toString())
                // Never go back: the app has seen everything up to `since`.
                .putLong("since", Math.max(since, prefs.getLong("since", 0)))
                .apply();

        ListenService.channelsChanged();   // listening in the background: reconnect with the new list
        WorkManager wm = WorkManager.getInstance(ctx);
        if (channels.length() == 0) { wm.cancelUniqueWork(WORK); call.resolve(); return; }
        PeriodicWorkRequest req = new PeriodicWorkRequest.Builder(MessagesWorker.class, 15, TimeUnit.MINUTES)
                .setConstraints(new Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
                .build();
        wm.enqueueUniquePeriodicWork(WORK, ExistingPeriodicWorkPolicy.KEEP, req);
        call.resolve();
    }

    // Shown after a few seconds, so a chat you're reading on your computer right now doesn't buzz
    // the phone: if it's marked read meanwhile (clearChannel), the notification is dropped.
    private static final long WAIT_MS = 5000;

    @PluginMethod
    public void showMessage(PluginCall call) {
        Context ctx = getContext().getApplicationContext();
        String topic = call.getString("topic", "");
        String id = call.getString("id", ""), from = call.getString("from", "Someone"), channel = call.getString("channel", "Messages"), text = call.getString("text", "");
        boolean nudge = call.getBoolean("nudge", false), quiet = call.getBoolean("quiet", false);
        long asked = System.currentTimeMillis();
        long time = call.getDouble("time", (double) (asked / 1000)).longValue();   // the message's relay time (what read marks compare with)
        new android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(() -> {
            SharedPreferences prefs = ctx.getSharedPreferences(MessagesWorker.PREFS, Context.MODE_PRIVATE);
            if (prefs.getLong("cleared_" + topic, 0) >= asked) return;   // read elsewhere in the meantime
            MessagesWorker.show(ctx, id, from, channel, text, topic, nudge, quiet);
            if (!topic.isEmpty()) prefs.edit().putLong("shown_" + topic, Math.max(time, prefs.getLong("shown_" + topic, 0))).apply();
        }, WAIT_MS);
        call.resolve();
    }

    @PluginMethod
    public void clearChannel(PluginCall call) {
        MessagesWorker.clearChannel(getContext(), call.getString("topic", ""));
        call.resolve();
    }

    @PluginMethod
    public void readMarks(PluginCall call) {
        JSObject out = new JSObject();
        try { out.put("marks", new JSONObject(getContext().getSharedPreferences(MessagesWorker.PREFS, Context.MODE_PRIVATE).getString("readMarks", "{}"))); }
        catch (Exception e) { out.put("marks", new JSObject()); }
        call.resolve(out);
    }

    /** One check straight away (the periodic one won't run early). */
    @PluginMethod
    public void checkNow(PluginCall call) {
        WorkManager.getInstance(getContext()).enqueue(new androidx.work.OneTimeWorkRequest.Builder(MessagesWorker.class).build());
        call.resolve();
    }
}
