package com.partisan.pcc;

import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.service.notification.StatusBarNotification;

import androidx.annotation.NonNull;
import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import androidx.work.Worker;
import androidx.work.WorkerParameters;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Calendar;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Iterator;
import java.util.Map;
import java.util.Set;

/**
 * Checks your message channels for anything new while PCC is closed, and
 * shows it as a notification. Android runs this about every 15 minutes
 * (WorkManager); while the app is open, messages arrive straight away instead.
 * The channels, your settings and the last message seen come from the app
 * (MessagesPlugin). It reads the same relay as the app (ntfy.sh) and shows only
 * real messages (not focus status or countdown lists), and never:
 *   - our own, or ones sent from another of your linked devices (same profile id)
 *   - ones you've already read on another device (the read channel: how far you've
 *     read each chat, keyed by a hash of the chat's code)
 *   - chats or kinds you've switched off in More > Notifications
 * A chat's notifications are also taken away once you've read it elsewhere.
 */
public class MessagesWorker extends Worker {
    static final String PREFS = "pcc-messages";
    static final String CHANNEL = "messages";
    static final String NUDGE_CHANNEL = "nudges";

    public MessagesWorker(@NonNull Context context, @NonNull WorkerParameters params) { super(context, params); }

    @NonNull
    @Override
    public Result doWork() {
        try { FileInbox.catchUp(getApplicationContext()); } catch (Exception ignored) { }   // Send to phone, for phones not listening
        try { check(getApplicationContext()); return Result.success(); }
        catch (Exception e) { return Result.retry(); }
    }

    /**
     * One check: what's new on your channels since the last one. Run by WorkManager (about every
     * 15 minutes) and, the moment something arrives, by ListenService. While you're looking at
     * the app it only moves the bookmark on (the app shows those messages itself).
     */
    static synchronized void check(Context ctx) throws Exception {
        SharedPreferences prefs = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        {
            JSONArray channels = new JSONArray(prefs.getString("channels", "[]"));
            if (channels.length() == 0) return;
            String device = prefs.getString("device", "");
            String profile = prefs.getString("profile", "");
            String readTopic = prefs.getString("readTopic", "");
            JSONObject settings = new JSONObject(prefs.getString("settings", "{}"));
            long since = prefs.getLong("since", 0);
            Map<String, String> names = new HashMap<>();
            Set<String> muted = new HashSet<>();
            Map<String, String> hashes = new HashMap<>();   // topic -> its hash on the read channel
            StringBuilder topics = new StringBuilder();
            for (int i = 0; i < channels.length(); i++) {
                JSONObject c = channels.getJSONObject(i);
                String topic = c.getString("topic");
                if (!topic.matches("pcc[a-z2-7]{16}")) continue;
                names.put(topic, c.optString("name", "Messages"));
                if (c.optBoolean("muted", false)) muted.add(topic);
                hashes.put(topic, topicHash(topic));
                if (topics.length() > 0) topics.append(',');
                topics.append(topic);
            }
            if (topics.length() == 0) return;

            // How far you've read each chat on your other devices.
            Map<String, Long> read = new HashMap<>();
            if (readTopic.matches("pccread[0-9a-f]{24}")) {
                for (JSONObject event : poll("https://ntfy.sh/" + readTopic + "/json?poll=1&since=12h")) {
                    JSONObject p;
                    try { p = new JSONObject(event.optString("message", "")); } catch (Exception e) { continue; }
                    JSONObject r = p.optJSONObject("r");
                    if (r == null) continue;
                    for (Iterator<String> it = r.keys(); it.hasNext(); ) {
                        String k = it.next();
                        read.put(k, Math.max(read.getOrDefault(k, 0L), r.optLong(k, 0)));
                    }
                }
                // Stored too, so the app (when it next opens) and the next check know.
                JSONObject known = new JSONObject(prefs.getString("readMarks", "{}"));
                for (Map.Entry<String, Long> e : read.entrySet()) known.put(e.getKey(), Math.max(known.optLong(e.getKey(), 0), e.getValue()));
                prefs.edit().putString("readMarks", known.toString()).apply();
                for (Iterator<String> it = known.keys(); it.hasNext(); ) { String k = it.next(); read.put(k, Math.max(read.getOrDefault(k, 0L), known.optLong(k, 0))); }
                // Take away notifications for chats read elsewhere since we showed them.
                for (String topic : names.keySet()) {
                    long shown = prefs.getLong("shown_" + topic, 0);
                    Long mark = read.get(hashes.get(topic));
                    if (shown > 0 && mark != null && mark >= shown) clearChannel(ctx, topic);
                }
            }

            boolean chatsOn = settings.optBoolean("chats", true);
            boolean nudgesOn = settings.optBoolean("nudges", true);
            long newest = since;
            SharedPreferences.Editor edit = prefs.edit();
            for (JSONObject event : poll("https://ntfy.sh/" + topics + "/json?poll=1&since=" + (since > 0 ? String.valueOf(since) : "1h"))) {
                long time = event.optLong("time", 0);
                if (time <= since) continue;
                newest = Math.max(newest, time);
                JSONObject p;
                try { p = new JSONObject(event.optString("message", "")); } catch (Exception e) { continue; }
                if (p.optInt("v") != 1 || device.equals(p.optString("d"))) continue;
                if (!profile.isEmpty() && profile.equals(p.optString("p"))) continue;   // sent from another of your devices
                String kind = p.optString("k", "");
                String text = p.optString("t", "");
                if (text.isEmpty() || "status".equals(kind)) continue;
                String topic = event.optString("topic");
                Long mark = read.get(hashes.get(topic));
                if (mark != null && time <= mark) continue;                          // already read elsewhere
                boolean nudge = "nudge".equals(kind);
                if (!chatsOn || muted.contains(topic) || (nudge && !nudgesOn)) continue;
                if (MainActivity.visible) continue;   // on screen right now: the app shows it
                show(ctx, event.optString("id"), p.optString("f", "Someone"), names.getOrDefault(topic, "Messages"), text, topic, nudge, quietNow(settings));
                edit.putLong("shown_" + topic, time);
            }
            edit.putLong("since", newest).apply();
        }
    }

    private static java.util.List<JSONObject> poll(String address) throws Exception {
        java.util.List<JSONObject> out = new java.util.ArrayList<>();
        HttpURLConnection conn = (HttpURLConnection) new URL(address).openConnection();
        conn.setConnectTimeout(15000);
        conn.setReadTimeout(20000);
        try (BufferedReader in = new BufferedReader(new InputStreamReader(conn.getInputStream(), StandardCharsets.UTF_8))) {
            String line;
            while ((line = in.readLine()) != null) {
                if (line.trim().isEmpty()) continue;
                JSONObject event = new JSONObject(line);
                if ("message".equals(event.optString("event"))) out.add(event);
            }
        } finally { conn.disconnect(); }
        return out;
    }

    /** The same hash the apps use for a chat on the read channel: SHA-256 of its topic, first 16 hex characters. */
    static String topicHash(String topic) {
        try {
            byte[] d = MessageDigest.getInstance("SHA-256").digest(topic.getBytes(StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 8; i++) sb.append(String.format("%02x", d[i]));
            return sb.toString();
        } catch (Exception e) { return ""; }
    }

    /** Quiet hours (More > Notifications): 11 PM to 7 AM, notifications arrive without a sound. */
    static boolean quietNow(JSONObject settings) {
        if (!settings.optBoolean("quiet", false)) return false;
        int h = Calendar.getInstance().get(Calendar.HOUR_OF_DAY);
        return h >= 23 || h < 7;
    }

    /** A message notification, tagged with its chat so it can be taken away once the chat is read. */
    static void show(Context ctx, String id, String from, String channel, String text, String topic, boolean nudge, boolean quiet) {
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm.getNotificationChannel(CHANNEL) == null) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, "Messages", NotificationManager.IMPORTANCE_HIGH);
            ch.setDescription("Messages from your channels.");
            nm.createNotificationChannel(ch);
        }
        if (nm.getNotificationChannel(NUDGE_CHANNEL) == null) {
            NotificationChannel ch = new NotificationChannel(NUDGE_CHANNEL, "Nudges", NotificationManager.IMPORTANCE_HIGH);
            ch.setDescription("One-tap nudges like \"Thinking of you\".");
            nm.createNotificationChannel(ch);
        }
        Intent open = new Intent(ctx, MainActivity.class).setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        PendingIntent tap = PendingIntent.getActivity(ctx, 2, open, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        NotificationCompat.Builder b = new NotificationCompat.Builder(ctx, nudge ? NUDGE_CHANNEL : CHANNEL)
                .setSmallIcon(R.drawable.ic_message)
                .setContentTitle(from + " · " + channel)
                .setContentText(text)
                .setStyle(new NotificationCompat.BigTextStyle().bigText(text))
                .setCategory(NotificationCompat.CATEGORY_MESSAGE)
                .setAutoCancel(true)
                .setOnlyAlertOnce(true)   // the app and the background check may both post the same message: buzz once
                .setSilent(quiet)
                .setGroup("pcc-messages")
                .setContentIntent(tap);
        try { NotificationManagerCompat.from(ctx).notify(topic, ("msg" + id).hashCode(), b.build()); }
        catch (SecurityException ignored) { }
        followUp(ctx);
    }

    /** A check a couple of minutes later, to take the notification away if you read the chat on your computer meanwhile. */
    static void followUp(Context ctx) {
        androidx.work.OneTimeWorkRequest req = new androidx.work.OneTimeWorkRequest.Builder(MessagesWorker.class)
                .setInitialDelay(2, java.util.concurrent.TimeUnit.MINUTES)
                .setConstraints(new androidx.work.Constraints.Builder().setRequiredNetworkType(androidx.work.NetworkType.CONNECTED).build())
                .build();
        androidx.work.WorkManager.getInstance(ctx).enqueueUniqueWork("pcc-read-check", androidx.work.ExistingWorkPolicy.REPLACE, req);
    }

    /** Takes away every notification of one chat. */
    static void clearChannel(Context ctx, String topic) {
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        try {
            for (StatusBarNotification n : nm.getActiveNotifications()) if (topic.equals(n.getTag())) nm.cancel(n.getTag(), n.getId());
        } catch (Exception ignored) { }
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().remove("shown_" + topic).putLong("cleared_" + topic, System.currentTimeMillis()).apply();
    }
}
