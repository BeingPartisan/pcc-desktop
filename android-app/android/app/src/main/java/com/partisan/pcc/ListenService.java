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
import android.net.ConnectivityManager;
import android.net.Network;
import android.os.BatteryManager;
import android.os.Build;
import android.os.IBinder;
import android.os.PowerManager;
import android.util.Log;

import androidx.core.app.NotificationCompat;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.TimeUnit;

/**
 * PCC listening in the background, with one quiet notification ("PCC is listening").
 *
 * Holds ONE connection to the relay (ntfy.sh) for your message channels and the read channel.
 * The relay sends a tiny keep-alive every 45 s and the phone sleeps in between, so it costs
 * little battery; anything new arrives straight away instead of at the next 15-minute check
 * (MessagesWorker, which still runs as a fallback and does the actual checking either way).
 * The same service watches the charger for Sounds and actions (PowerService's rules), so
 * there's only ever one notification. On by default; More › Notifications › "Listen in the
 * background" turns it off (then only the charger rules, if any, keep it running).
 */
public class ListenService extends Service {
    static final String PREFS = "pcc-listen";
    private static final String CHANNEL = "listening";
    private static final int NOTE_ID = 7301;   // the same id the charger watcher used, so the old notification is replaced
    private static final long QUIET_LIMIT_MS = 100_000;   // no keep-alive for this long: the connection is dead

    private static ListenService running;

    private BroadcastReceiver power;
    private boolean first = true, lowSaid = false, fullSaid = false;
    private volatile boolean alive;
    private volatile HttpURLConnection conn;
    private Thread stream;
    private final Object nap = new Object();
    private ConnectivityManager.NetworkCallback netWatch;
    private final ScheduledExecutorService work = Executors.newSingleThreadScheduledExecutor();
    private ScheduledFuture<?> pendingCheck;

    // --- switching on and off ---

    static boolean listenOn(Context ctx) { return ctx.getSharedPreferences(PREFS, MODE_PRIVATE).getBoolean("on", true); }

    static void setListenOn(Context ctx, boolean on) {
        ctx.getSharedPreferences(PREFS, MODE_PRIVATE).edit().putBoolean("on", on).apply();
        sync(ctx);
    }

    /** Start, refresh or stop the service to match the settings. */
    static void sync(Context ctx) {
        Context app = ctx.getApplicationContext();
        Intent i = new Intent(app, ListenService.class);
        if (listenOn(app) || PowerService.needed(app)) {
            try {
                if (Build.VERSION.SDK_INT >= 26) app.startForegroundService(i); else app.startService(i);
            } catch (Exception ignored) { /* not allowed from the background right now; tried again when the app opens or the phone restarts */ }
        } else app.stopService(i);
    }

    /** The channels changed (MessagesPlugin): reconnect with the new list. */
    static void channelsChanged() {
        ListenService s = running;
        if (s != null) s.reconnect();
    }

    static boolean isRunning() { return running != null; }

    static boolean batteryFree(Context ctx) {
        PowerManager pm = (PowerManager) ctx.getSystemService(POWER_SERVICE);
        return pm != null && pm.isIgnoringBatteryOptimizations(ctx.getPackageName());
    }

    // --- the service ---

    @Override
    public void onCreate() {
        super.onCreate();
        running = this;
        startForegroundNow();
        if (PowerService.needed(this)) watchPower();
        if (listenOn(this)) startStream();
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        boolean listen = listenOn(this), charger = PowerService.needed(this);
        if (!listen && !charger) { stopSelf(); return START_NOT_STICKY; }
        startForegroundNow();   // the text follows what it's listening for
        if (charger && power == null) watchPower();
        if (!charger && power != null) { try { unregisterReceiver(power); } catch (Exception ignored) { } power = null; }
        if (listen && stream == null) startStream();
        if (!listen && stream != null) stopStream();
        return START_STICKY;
    }

    @Override
    public void onDestroy() {
        running = null;
        stopStream();
        if (power != null) try { unregisterReceiver(power); } catch (Exception ignored) { }
        work.shutdownNow();
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) { return null; }

    private void startForegroundNow() {
        NotificationManager nm = getSystemService(NotificationManager.class);
        if (Build.VERSION.SDK_INT >= 26 && nm.getNotificationChannel(CHANNEL) == null) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, "PCC listening", NotificationManager.IMPORTANCE_MIN);
            ch.setDescription("Keeps PCC listening for messages, your classes, your PC and your charger while the app is closed.");
            ch.setShowBadge(false);
            nm.createNotificationChannel(ch);
        }
        // The old charger-only channel isn't used any more.
        if (Build.VERSION.SDK_INT >= 26 && nm.getNotificationChannel("power-watch") != null) nm.deleteNotificationChannel("power-watch");
        boolean listen = listenOn(this), charger = PowerService.needed(this);
        String title = listen ? "PCC is listening" : "Listening for your charger";
        String text = listen ? (charger ? "For messages, your PC and your charger. Turn it off in PCC › More." : "For messages and your PC. Turn it off in PCC › More.")
                : "For your Sounds and actions. Turn them off in PCC › More.";
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
        Notification n = new NotificationCompat.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_island)
                .setContentTitle(title)
                .setContentText(text)
                .setPriority(NotificationCompat.PRIORITY_MIN)
                .setOngoing(true)
                .setSilent(true)
                .setShowWhen(false)
                .setContentIntent(open)
                .build();
        if (Build.VERSION.SDK_INT >= 34) startForeground(NOTE_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
        else startForeground(NOTE_ID, n);
    }

    // --- the charger and battery (Sounds and actions) ---

    private void watchPower() {
        first = true;
        power = new BroadcastReceiver() {
            @Override
            public void onReceive(Context c, Intent intent) {
                String a = intent.getAction();
                if (Intent.ACTION_POWER_CONNECTED.equals(a)) PowerService.fire(c, "charger-in", "Charger plugged in");
                else if (Intent.ACTION_POWER_DISCONNECTED.equals(a)) PowerService.fire(c, "charger-out", "Charger unplugged");
                else if (Intent.ACTION_BATTERY_CHANGED.equals(a)) battery(intent);
            }
        };
        IntentFilter f = new IntentFilter();
        f.addAction(Intent.ACTION_POWER_CONNECTED);
        f.addAction(Intent.ACTION_POWER_DISCONNECTED);
        f.addAction(Intent.ACTION_BATTERY_CHANGED);
        registerReceiver(power, f);
    }

    // Below 20% (once, until it's charged again) and full while charging (once per charge).
    private void battery(Intent intent) {
        int level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1), scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
        if (level < 0 || scale <= 0) return;
        int pct = Math.round(level * 100f / scale);
        boolean plugged = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0;
        if (first) { first = false; lowSaid = pct <= 20 && !plugged; fullSaid = pct >= 100 && plugged; return; }
        if (plugged || pct > 25) lowSaid = false;
        if (!plugged) fullSaid = false;
        if (!plugged && pct <= 20 && !lowSaid) { lowSaid = true; PowerService.fire(this, "battery-low", "Battery at " + pct + "%"); }
        if (plugged && pct >= 100 && !fullSaid) { fullSaid = true; PowerService.fire(this, "battery-full", "Battery full"); }
    }

    // --- the relay stream ---

    /** The channels to listen to: your message channels, the read channel (from MessagesPlugin) and files from your PC (FileInbox). */
    private Set<String> topics() {
        Set<String> out = new LinkedHashSet<>();
        SharedPreferences p = getSharedPreferences(MessagesWorker.PREFS, MODE_PRIVATE);
        try {
            JSONArray channels = new JSONArray(p.getString("channels", "[]"));
            for (int i = 0; i < channels.length(); i++) {
                String t = channels.getJSONObject(i).optString("topic");
                if (t.matches("pcc[a-z2-7]{16}")) out.add(t);
            }
        } catch (Exception ignored) { }
        String read = p.getString("readTopic", "");
        if (read.matches("pccread[0-9a-f]{24}") && !out.isEmpty()) out.add(read);
        String files = FileInbox.topic(this);
        if (!files.isEmpty()) out.add(files);
        return out;
    }

    private void startStream() {
        alive = true;
        stream = new Thread(this::loop, "pcc-listen");
        stream.start();
        ConnectivityManager cm = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
        if (cm != null && netWatch == null) {
            netWatch = new ConnectivityManager.NetworkCallback() {
                @Override public void onAvailable(Network network) { reconnect(); }   // back online or a new network: don't wait out the backoff
            };
            try { cm.registerDefaultNetworkCallback(netWatch); } catch (Exception ignored) { netWatch = null; }
        }
    }

    private void stopStream() {
        alive = false;
        ConnectivityManager cm = (ConnectivityManager) getSystemService(CONNECTIVITY_SERVICE);
        if (cm != null && netWatch != null) try { cm.unregisterNetworkCallback(netWatch); } catch (Exception ignored) { }
        netWatch = null;
        dropConnection();
        synchronized (nap) { nap.notifyAll(); }
        stream = null;
    }

    private void reconnect() {
        dropConnection();
        synchronized (nap) { nap.notifyAll(); }
    }

    private void dropConnection() {
        HttpURLConnection c = conn;
        if (c != null) new Thread(c::disconnect).start();   // disconnect() can block on the network: never on the main thread
    }

    private void loop() {
        long backoff = 5_000;
        while (alive) {
            Set<String> topics = topics();
            if (topics.isEmpty()) { rest(10 * 60_000); continue; }   // nothing to listen to yet; woken early when channels change
            try {
                URL url = new URL("https://ntfy.sh/" + String.join(",", topics) + "/json");
                HttpURLConnection c = (HttpURLConnection) url.openConnection();
                conn = c;
                c.setConnectTimeout(20_000);
                c.setReadTimeout((int) QUIET_LIMIT_MS);
                c.setRequestProperty("User-Agent", "PCC-Android");
                try (BufferedReader in = new BufferedReader(new InputStreamReader(c.getInputStream(), StandardCharsets.UTF_8))) {
                    backoff = 5_000;
                    Log.i("PCC-Listen", "connected, " + topics.size() + " channel(s)");
                    checkSoon(500);   // catch up on anything that came while we weren't connected
                    final String filesTopic = FileInbox.topic(this);
                    if (!filesTopic.isEmpty()) work.execute(() -> FileInbox.catchUp(getApplicationContext()));
                    String line;
                    while (alive && (line = in.readLine()) != null) {
                        dueCheck();   // every line (keep-alives too) wakes us: a class change may be due
                        if (line.isEmpty()) continue;
                        JSONObject e;
                        try { e = new JSONObject(line); } catch (Exception bad) { continue; }
                        if (!"message".equals(e.optString("event"))) continue;
                        Log.i("PCC-Listen", "something new");
                        if (e.optString("topic").equals(FileInbox.topic(this))) { final JSONObject fe = e; work.execute(() -> FileInbox.handle(getApplicationContext(), fe)); }
                        else checkSoon(1_500);
                    }
                }
            } catch (Exception ex) {
                Log.i("PCC-Listen", "dropped (" + ex.getClass().getSimpleName() + "), again in " + (backoff / 1000) + " s");   // timed out, offline...
            } finally {
                HttpURLConnection c = conn;
                conn = null;
                if (c != null) try { c.disconnect(); } catch (Exception ignored) { }
            }
            if (!alive) break;
            rest(backoff);
            backoff = Math.min(backoff * 2, 60_000);
        }
    }

    private void dueCheck() {
        try { work.execute(() -> { try { Island.refreshIfDue(getApplicationContext()); } catch (Exception ignored) { } }); } catch (Exception ignored) { }
    }

    private void rest(long ms) {
        synchronized (nap) { try { nap.wait(ms); } catch (InterruptedException ignored) { } }
    }

    /** Runs the message check shortly (several events in a row make one check). */
    private synchronized void checkSoon(long delayMs) {
        if (pendingCheck != null && !pendingCheck.isDone()) return;
        try {
            pendingCheck = work.schedule(() -> {
                try { MessagesWorker.check(getApplicationContext()); } catch (Exception ignored) { }
            }, delayMs, TimeUnit.MILLISECONDS);
        } catch (Exception ignored) { /* shutting down */ }
    }
}
