package com.partisan.pcc;

import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.res.AssetFileDescriptor;
import android.media.AudioAttributes;
import android.media.MediaPlayer;
import android.os.Build;

import androidx.core.app.NotificationCompat;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.util.Calendar;

/**
 * Sounds and actions for the charger and the battery, with PCC closed.
 *
 * Android only tells running apps about the charger, so while a rule needs it (charger plugged
 * in / unplugged, battery below 20%, battery full) ListenService keeps running and watches it
 * (one notification for everything PCC listens for). This class holds the rules and plays them.
 * The rules come from the app (SoundsPlugin.configure).
 */
public final class PowerService {
    static final String PREFS = "pcc-sounds";
    private static final String ALERTS = "sound-alerts";

    private PowerService() { }

    /** Start or stop the background service to match the rules (and the listening setting). */
    static void sync(Context ctx) { ListenService.sync(ctx); }

    static boolean needed(Context ctx) {
        SharedPreferences p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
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

    /** Runs every rule for this trigger: sound (not in quiet hours), notification, and tells the app (confetti). */
    static void fire(Context ctx, String trigger, String detail) {
        SharedPreferences p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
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
}
