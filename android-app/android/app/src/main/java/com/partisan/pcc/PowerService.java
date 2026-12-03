package com.partisan.pcc;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;
import android.content.res.AssetFileDescriptor;
import android.media.AudioAttributes;
import android.media.MediaPlayer;
import android.os.BatteryManager;
import android.os.Build;
import android.os.IBinder;

import androidx.core.app.NotificationCompat;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.util.Calendar;

/**
 * Sounds and actions for the charger and the battery, with PCC closed.
 *
 * Android only tells running apps about the charger, so while a rule needs it
 * (charger plugged in / unplugged, battery below 20%, battery full) this small
 * service keeps running, with the quiet notification Android requires
 * ("Listening for your charger"). With no such rule it stops and the
 * notification goes away. The rules come from the app (SoundsPlugin.configure).
 */
public class PowerService extends Service {
    static final String PREFS = "pcc-sounds";
    private static final String CHANNEL = "power-watch";
    private static final String ALERTS = "sound-alerts";
    private static final int NOTE_ID = 7301;

    private BroadcastReceiver receiver;
    private boolean first = true, lowSaid = false, fullSaid = false;

    /** Start or stop the service to match the rules. */
    static void sync(Context ctx) {
        Context app = ctx.getApplicationContext();
        Intent i = new Intent(app, PowerService.class);
        if (needed(app)) {
            try {
                if (Build.VERSION.SDK_INT >= 26) app.startForegroundService(i); else app.startService(i);
            } catch (Exception ignored) { /* not allowed right now (e.g. in the background); the app tries again when it opens */ }
        } else app.stopService(i);
    }

    static boolean needed(Context ctx) {
        SharedPreferences p = ctx.getSharedPreferences(PREFS, MODE_PRIVATE);
        if (!p.getBoolean("on", true)) return false;
        try {
            JSONArray rules = new JSONArray(p.getString("rules", "[]"));
            for (int i = 0; i < rules.length(); i++) {
                JSONObject r = rules.getJSONObject(i);
                if (r.optBoolean("on") && isPower(r.optString("trigger"))) return true;
            }
        } catch (Exception ignored) { }
        return false;
    }

    static boolean isPower(String trigger) {
        return trigger.equals("charger-in") || trigger.equals("charger-out") || trigger.equals("battery-low") || trigger.equals("battery-full");
    }

    @Override
    public void onCreate() {
        super.onCreate();
        NotificationManager nm = getSystemService(NotificationManager.class);
        if (Build.VERSION.SDK_INT >= 26 && nm.getNotificationChannel(CHANNEL) == null) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, "Charger and battery watcher", NotificationManager.IMPORTANCE_MIN);
            ch.setDescription("Keeps Sounds and actions working for the charger and battery while PCC is closed.");
            ch.setShowBadge(false);
            nm.createNotificationChannel(ch);
        }
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
        Notification n = new NotificationCompat.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_island)
                .setContentTitle("Listening for your charger")
                .setContentText("For your Sounds and actions. Turn them off in PCC › More.")
                .setPriority(NotificationCompat.PRIORITY_MIN)
                .setOngoing(true)
                .setSilent(true)
                .setContentIntent(open)
                .build();
        if (Build.VERSION.SDK_INT >= 34) startForeground(NOTE_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
        else startForeground(NOTE_ID, n);

        receiver = new BroadcastReceiver() {
            @Override
            public void onReceive(Context c, Intent intent) {
                String a = intent.getAction();
                if (Intent.ACTION_POWER_CONNECTED.equals(a)) fire("charger-in", "Charger plugged in");
                else if (Intent.ACTION_POWER_DISCONNECTED.equals(a)) fire("charger-out", "Charger unplugged");
                else if (Intent.ACTION_BATTERY_CHANGED.equals(a)) battery(intent);
            }
        };
        IntentFilter f = new IntentFilter();
        f.addAction(Intent.ACTION_POWER_CONNECTED);
        f.addAction(Intent.ACTION_POWER_DISCONNECTED);
        f.addAction(Intent.ACTION_BATTERY_CHANGED);
        registerReceiver(receiver, f);
    }

    // Below 20% (once, until it's charged again) and full while charging (once per charge).
    private void battery(Intent intent) {
        int level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1), scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
        if (level < 0 || scale <= 0) return;
        int pct = Math.round(level * 100f / scale);
        boolean plugged = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0;
        if (first) {   // how things are when the service starts: nothing to say yet
            first = false; lowSaid = pct <= 20 && !plugged; fullSaid = pct >= 100 && plugged; return;
        }
        if (plugged || pct > 25) lowSaid = false;
        if (!plugged) fullSaid = false;
        if (!plugged && pct <= 20 && !lowSaid) { lowSaid = true; fire("battery-low", "Battery at " + pct + "%"); }
        if (plugged && pct >= 100 && !fullSaid) { fullSaid = true; fire("battery-full", "Battery full"); }
    }

    private void fire(String trigger, String detail) {
        fire(this, trigger, detail);
    }

    /** Runs every rule for this trigger: sound (not in quiet hours), notification, and tells the app (confetti). */
    static void fire(Context ctx, String trigger, String detail) {
        SharedPreferences p = ctx.getSharedPreferences(PREFS, MODE_PRIVATE);
        if (!p.getBoolean("on", true)) return;
        boolean confetti = false, any = false;
        try {
            JSONArray rules = new JSONArray(p.getString("rules", "[]"));
            for (int i = 0; i < rules.length(); i++) {
                JSONObject r = rules.getJSONObject(i);
                if (!r.optBoolean("on") || !trigger.equals(r.optString("trigger"))) continue;
                any = true;
                if (!quietNow(p)) play(ctx, r.optString("sound"), r.optString("filePath"), p.getInt("volume", 70) / 100f);
                if (r.optBoolean("notify")) notifyAlert(ctx, detail);
                if (r.optBoolean("confetti")) confetti = true;
            }
        } catch (Exception ignored) { }
        if (any) SoundsPlugin.emitPower(trigger, confetti);
    }

    static boolean quietNow(SharedPreferences p) {
        if (!p.getBoolean("quiet", true)) return false;
        int h = Calendar.getInstance().get(Calendar.HOUR_OF_DAY);
        return h >= 23 || h < 7;
    }

    /** A built-in sound (www/sounds/<id>.wav, inside the app) or a file of your own. */
    static void play(Context ctx, String sound, String filePath, float volume) {
        if (sound == null || sound.isEmpty()) return;
        MediaPlayer mp = new MediaPlayer();
        try {
            mp.setAudioAttributes(new AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_NOTIFICATION_EVENT)
                    .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build());
            if (sound.startsWith("file:")) {
                if (filePath == null || filePath.isEmpty() || !new File(filePath).exists()) { mp.release(); return; }
                mp.setDataSource(filePath);
            } else {
                AssetFileDescriptor afd = ctx.getAssets().openFd("public/sounds/" + sound + ".wav");
                mp.setDataSource(afd.getFileDescriptor(), afd.getStartOffset(), afd.getLength());
                afd.close();
            }
            mp.setVolume(volume, volume);
            mp.setOnCompletionListener(MediaPlayer::release);
            mp.setOnErrorListener((m, w, e) -> { m.release(); return true; });
            mp.prepare();
            mp.start();
        } catch (Exception e) { mp.release(); }
    }

    static void notifyAlert(Context ctx, String text) {
        NotificationManager nm = ctx.getSystemService(NotificationManager.class);
        if (Build.VERSION.SDK_INT >= 26 && nm.getNotificationChannel(ALERTS) == null) {
            NotificationChannel ch = new NotificationChannel(ALERTS, "Sounds and actions", NotificationManager.IMPORTANCE_DEFAULT);
            ch.setSound(null, null);   // the rule plays its own sound
            nm.createNotificationChannel(ch);
        }
        PendingIntent open = PendingIntent.getActivity(ctx, 0, new Intent(ctx, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
        nm.notify(7302, new NotificationCompat.Builder(ctx, ALERTS)
                .setSmallIcon(R.drawable.ic_island)
                .setContentTitle("PCC")
                .setContentText(text)
                .setAutoCancel(true)
                .setContentIntent(open)
                .build());
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (!needed(this)) { stopSelf(); return START_NOT_STICKY; }
        return START_STICKY;
    }

    @Override
    public void onDestroy() {
        if (receiver != null) try { unregisterReceiver(receiver); } catch (Exception ignored) { }
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) { return null; }
}
