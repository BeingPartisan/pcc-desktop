package com.partisan.pcc;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.provider.MediaStore;
import android.util.Base64;
import android.util.Log;
import android.webkit.MimeTypeMap;

import androidx.core.app.NotificationCompat;
import androidx.core.content.FileProvider;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.zip.Inflater;

import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/**
 * Send to phone: files from your PC's Shelf.
 *
 * The PC posts a sealed note on the files channel ('pccfile' + 24 hex of SHA-256(code + '|files')),
 * sealed with the sync key like everything else (JSON -> raw deflate -> AES-256-GCM, IV first, tag last,
 * base64url):  { v: 1, kind: 'file', id, name, size, from, att, lan? }
 *   att  the file is attached to the same relay message, sealed (AES-256-GCM, no deflate), up to 2 MB
 *   lan  otherwise: a one-off address on the PC's own little server, fetched over the same Wi-Fi
 * The file goes to Downloads/PCC and a notification opens it.
 *
 * The sync page (sync.js) hands over the channel and key with Listen.setFiles; ListenService calls
 * handle() for each event on the channel and catchUp() whenever it connects (and MessagesWorker every
 * 15 minutes, for phones that don't listen in the background). The relay keeps attachments ~3 hours.
 */
final class FileInbox {
    static final String PREFS = "pcc-files";
    private static final String CHANNEL = "files";
    private static final long MAX_LAN = 2L * 1024 * 1024 * 1024;

    private FileInbox() { }

    static SharedPreferences prefs(Context ctx) { return ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE); }

    static String topic(Context ctx) {
        String t = prefs(ctx).getString("topic", "");
        return t.matches("pccfile[0-9a-f]{24}") ? t : "";
    }

    static void setChannel(Context ctx, String topic, String keyB64) {
        SharedPreferences.Editor e = prefs(ctx).edit();
        if (topic == null || !topic.matches("pccfile[0-9a-f]{24}") || keyB64 == null || keyB64.isEmpty()) e.remove("topic").remove("key");
        else {
            if (!topic.equals(prefs(ctx).getString("topic", ""))) e.putLong("since", System.currentTimeMillis() / 1000 - 3 * 3600);
            e.putString("topic", topic).putString("key", keyB64);
        }
        e.apply();
    }

    static byte[] key(Context ctx) {   // also used by the widgets to seal Deck commands (WidgetData)
        String k = prefs(ctx).getString("key", "");
        if (k.isEmpty()) return null;
        try { byte[] b = Base64.decode(k, Base64.NO_WRAP); return b.length == 32 ? b : null; } catch (Exception e) { return null; }
    }

    /** Anything on the files channel since we last looked (the relay keeps it ~3 hours). */
    static synchronized void catchUp(Context ctx) {
        String topic = topic(ctx);
        if (topic.isEmpty()) return;
        long since = Math.max(prefs(ctx).getLong("since", 0), System.currentTimeMillis() / 1000 - 3 * 3600);
        try {
            HttpURLConnection c = (HttpURLConnection) new URL("https://ntfy.sh/" + topic + "/json?poll=1&since=" + since).openConnection();
            c.setConnectTimeout(20_000); c.setReadTimeout(30_000);
            c.setRequestProperty("User-Agent", "PCC-Android");
            try (BufferedReader in = new BufferedReader(new InputStreamReader(c.getInputStream(), StandardCharsets.UTF_8))) {
                String line;
                while ((line = in.readLine()) != null) {
                    if (line.trim().isEmpty()) continue;
                    try { handle(ctx, new JSONObject(line)); } catch (Exception ignored) { }
                }
            } finally { c.disconnect(); }
        } catch (Exception e) { Log.i("PCC-Files", "catch-up failed: " + e.getClass().getSimpleName()); }
    }

    /** One relay event; ignores anything that isn't a new file note for us. */
    static synchronized void handle(Context ctx, JSONObject e) {
        if (!"message".equals(e.optString("event")) || !e.optString("topic").equals(topic(ctx))) return;
        String eventId = e.optString("id");
        if (seen(ctx, eventId)) return;
        byte[] key = key(ctx);
        if (key == null) return;
        JSONObject note;
        try { note = new JSONObject(open(key, e.optString("message"))); } catch (Exception bad) { markSeen(ctx, eventId, e.optLong("time")); return; }
        if (note.optInt("v") != 1 || !"file".equals(note.optString("kind"))) { markSeen(ctx, eventId, e.optLong("time")); return; }
        String name = cleanName(note.optString("name", "file"));
        String from = note.optString("from", "your PC");
        Log.i("PCC-Files", "a file from " + from + " (" + note.optLong("size") + " bytes)");
        Uri saved = null;
        String problem = null;
        try {
            JSONObject att = e.optJSONObject("attachment");
            if (note.optBoolean("att") && att != null && att.optString("url").startsWith("https://")) {
                byte[] sealed = download(att.optString("url"), 3 * 1024 * 1024);
                saved = save(ctx, name, openBytes(key, sealed));
            } else if (note.optString("lan").startsWith("http://")) {
                saved = fetchLan(ctx, note.optString("lan"), name);
            } else problem = "It's gone from the relay. Send it again.";
        } catch (Exception ex) {
            Log.i("PCC-Files", "couldn't fetch: " + ex);
            problem = note.optBoolean("att") ? "Couldn't download it. Send it again." : "Your phone needs the same Wi-Fi as your PC for big files.";
        }
        markSeen(ctx, eventId, e.optLong("time"));
        notifyFile(ctx, name, from, saved, problem);
    }

    // ----- crypto (the same as sync.js and PCC's SyncCrypto) -----

    static String open(byte[] key, String text) throws Exception {
        byte[] plain = gcm(key, Base64.decode(text, Base64.URL_SAFE | Base64.NO_WRAP | Base64.NO_PADDING));
        Inflater inf = new Inflater(true);
        inf.setInput(plain);
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        while (!inf.finished()) {
            int n = inf.inflate(buf);
            if (n == 0 && (inf.needsInput() || inf.needsDictionary())) break;
            out.write(buf, 0, n);
            if (out.size() > 1 << 20) throw new IllegalStateException("too big");
        }
        inf.end();
        return out.toString("UTF-8");
    }

    static byte[] openBytes(byte[] key, byte[] raw) throws Exception { return gcm(key, raw); }

    private static byte[] gcm(byte[] key, byte[] raw) throws Exception {
        if (raw.length < 28) throw new IllegalArgumentException("too short");
        Cipher c = Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.DECRYPT_MODE, new SecretKeySpec(key, "AES"), new GCMParameterSpec(128, raw, 0, 12));
        return c.doFinal(raw, 12, raw.length - 12);
    }

    // ----- fetching -----

    private static byte[] download(String url, int max) throws Exception {
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        c.setConnectTimeout(20_000); c.setReadTimeout(60_000);
        c.setRequestProperty("User-Agent", "PCC-Android");
        try (InputStream in = c.getInputStream()) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buf = new byte[16384];
            int n;
            while ((n = in.read(buf)) > 0) { out.write(buf, 0, n); if (out.size() > max) throw new IllegalStateException("too big"); }
            return out.toByteArray();
        } finally { c.disconnect(); }
    }

    /**
     * The PC's own server on your Wi-Fi (plain http to a local address, like the island's Phone tab).
     * A plain socket, so the app doesn't have to allow unencrypted web traffic everywhere just for this.
     */
    private static Uri fetchLan(Context ctx, String address, String name) throws Exception {
        URL u = new URL(address);
        String host = u.getHost();
        if (!onMyNetwork(host)) throw new SecurityException("not on this phone's network: " + host);
        try (Socket s = new Socket()) {
            s.connect(new InetSocketAddress(host, u.getPort() > 0 ? u.getPort() : 80), 8_000);
            s.setSoTimeout(30_000);
            OutputStream o = s.getOutputStream();
            o.write(("GET " + u.getFile() + " HTTP/1.1\r\nHost: " + host + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
            o.flush();
            InputStream in = s.getInputStream();
            String status = readLine(in);
            if (!status.matches("HTTP/1\\.[01] 200.*")) throw new IllegalStateException("PC said " + status);
            long length = -1;
            for (String h = readLine(in); !h.isEmpty(); h = readLine(in)) {
                int i = h.indexOf(':');
                if (i > 0 && h.substring(0, i).trim().equalsIgnoreCase("content-length")) length = Long.parseLong(h.substring(i + 1).trim());
            }
            if (length < 0 || length > MAX_LAN) throw new IllegalStateException("bad length");
            return saveStream(ctx, name, in, length);
        }
    }

    /**
     * The PC must be on the same network as this phone (same subnet as one of its own addresses).
     * Not just "192.168.x.x": some routers (a college's, say) hand out other ranges, like 20.0.x.x.
     */
    static boolean onMyNetwork(String host) {
        try {
            byte[] target = java.net.InetAddress.getByName(host).getAddress();
            if (target.length != 4) return false;
            for (java.net.NetworkInterface ni : java.util.Collections.list(java.net.NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (java.net.InterfaceAddress ia : ni.getInterfaceAddresses()) {
                    byte[] mine = ia.getAddress().getAddress();
                    int prefix = ia.getNetworkPrefixLength();
                    if (mine.length != 4 || prefix < 8 || prefix > 30) continue;
                    int a = ((mine[0] & 255) << 24) | ((mine[1] & 255) << 16) | ((mine[2] & 255) << 8) | (mine[3] & 255);
                    int b = ((target[0] & 255) << 24) | ((target[1] & 255) << 16) | ((target[2] & 255) << 8) | (target[3] & 255);
                    int mask = -1 << (32 - prefix);
                    if ((a & mask) == (b & mask)) return true;
                }
            }
        } catch (Exception ignored) { }
        return false;
    }

    static String readLine(InputStream in) throws Exception {
        StringBuilder b = new StringBuilder();
        int ch;
        while ((ch = in.read()) >= 0 && ch != '\n') { if (ch != '\r') b.append((char) ch); if (b.length() > 8192) throw new IllegalStateException("header too long"); }
        if (ch < 0 && b.length() == 0) throw new java.io.EOFException();
        return b.toString();
    }

    // ----- saving to Downloads/PCC -----

    private static Uri save(Context ctx, String name, byte[] data) throws Exception {
        return saveStream(ctx, name, new java.io.ByteArrayInputStream(data), data.length);
    }

    static Uri saveStream(Context ctx, String name, InputStream in, long length) throws Exception {   // also ShelfPlugin
        String mime = mimeOf(name);
        if (Build.VERSION.SDK_INT >= 29) {
            ContentResolver cr = ctx.getContentResolver();
            ContentValues v = new ContentValues();
            v.put(MediaStore.Downloads.DISPLAY_NAME, name);
            v.put(MediaStore.Downloads.MIME_TYPE, mime);
            v.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/PCC");
            v.put(MediaStore.Downloads.IS_PENDING, 1);
            Uri uri = cr.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v);
            if (uri == null) throw new IllegalStateException("Downloads refused the file");
            try (OutputStream out = cr.openOutputStream(uri)) {
                copy(in, out, length);
            } catch (Exception ex) { cr.delete(uri, null, null); throw ex; }
            v.clear();
            v.put(MediaStore.Downloads.IS_PENDING, 0);
            cr.update(uri, v, null, null);
            return uri;
        }
        // Android 9 and older: the app's own Downloads folder (no storage permission needed).
        File dir = new File(ctx.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), "PCC");
        if (!dir.exists() && !dir.mkdirs()) throw new IllegalStateException("no folder");
        File f = new File(dir, name);
        for (int i = 2; f.exists(); i++) f = new File(dir, i + "-" + name);
        try (OutputStream out = new FileOutputStream(f)) { copy(in, out, length); }
        return FileProvider.getUriForFile(ctx, ctx.getPackageName() + ".fileprovider", f);
    }

    private static void copy(InputStream in, OutputStream out, long length) throws Exception {
        byte[] buf = new byte[65536];
        long left = length;
        while (left > 0) {
            int n = in.read(buf, 0, (int) Math.min(buf.length, left));
            if (n < 0) throw new java.io.EOFException("the file stopped halfway");
            out.write(buf, 0, n);
            left -= n;
        }
    }

    private static String mimeOf(String name) {
        int dot = name.lastIndexOf('.');
        String m = dot > 0 ? MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substring(dot + 1).toLowerCase()) : null;
        return m != null ? m : "application/octet-stream";
    }

    private static String cleanName(String n) {
        String c = n.replaceAll("[\\\\/:*?\"<>|\\p{Cntrl}]", "_").trim();
        if (c.startsWith(".")) c = "_" + c;
        if (c.isEmpty()) c = "file";
        return c.length() > 120 ? c.substring(c.length() - 120) : c;
    }

    // ----- notification -----

    private static void notifyFile(Context ctx, String name, String from, Uri saved, String problem) {
        NotificationManager nm = ctx.getSystemService(NotificationManager.class);
        if (nm == null) return;
        if (Build.VERSION.SDK_INT >= 26 && nm.getNotificationChannel(CHANNEL) == null) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, "Files from your PC", NotificationManager.IMPORTANCE_DEFAULT);
            ch.setDescription("Files you send from PCC's Shelf on your computer.");
            nm.createNotificationChannel(ch);
        }
        int id = 7400 + (int) (Math.abs((long) name.hashCode() + System.currentTimeMillis() / 1000) % 500);
        NotificationCompat.Builder b = new NotificationCompat.Builder(ctx, CHANNEL)
                .setSmallIcon(R.drawable.ic_message)
                .setAutoCancel(true)
                .setCategory(Notification.CATEGORY_STATUS);
        if (saved != null) {
            Intent view = new Intent(Intent.ACTION_VIEW).setDataAndType(saved, mimeOf(name))
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_ACTIVITY_NEW_TASK);
            PendingIntent pi = PendingIntent.getActivity(ctx, id, Intent.createChooser(view, "Open with").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
                    PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
            b.setContentTitle(name).setContentText("From " + from + ". Saved in Downloads › PCC.").setContentIntent(pi);
        } else {
            b.setContentTitle("Couldn't get " + name).setContentText(problem != null ? problem : "Send it again from your PC.");
        }
        try { nm.notify("pcc-file", id, b.build()); } catch (SecurityException ignored) { }
    }

    // ----- seen events (the stream and the catch-up can both see one) -----

    private static boolean seen(Context ctx, String id) {
        try { JSONArray a = new JSONArray(prefs(ctx).getString("seen", "[]")); for (int i = 0; i < a.length(); i++) if (id.equals(a.optString(i))) return true; } catch (Exception ignored) { }
        return false;
    }

    private static void markSeen(Context ctx, String id, long time) {
        JSONArray out = new JSONArray();
        try {
            JSONArray a = new JSONArray(prefs(ctx).getString("seen", "[]"));
            for (int i = Math.max(0, a.length() - 49); i < a.length(); i++) out.put(a.optString(i));
        } catch (Exception ignored) { }
        out.put(id);
        SharedPreferences.Editor e = prefs(ctx).edit().putString("seen", out.toString());
        if (time > prefs(ctx).getLong("since", 0)) e.putLong("since", time);
        e.apply();
    }
}
