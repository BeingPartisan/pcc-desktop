package com.partisan.pcc;

import android.appwidget.AppWidgetManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.widget.Toast;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.zip.Deflater;

import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/**
 * What the home-screen widgets show, handed over by the app whenever it draws (WidgetPlugin.update):
 *   { deck: { pc, id, topic, from, name }, classes: [{ s, r, a, b }], due: { t, n }, att: { name, pct, overall },
 *     cd: { t, date, days } }   (times in ms)
 * Also sends the Deck widget's buttons to the PC through the sync relay, sealed exactly like the app does
 * (AES-GCM with the sync key, deflate-raw, base64url) so the PC can't tell them apart. The PC drops Deck
 * messages older than 45 s, so a tap that can't get out never replays later.
 */
final class WidgetData {
    private static final String PREFS = "pcc_widgets";
    private WidgetData() {}

    static SharedPreferences prefs(Context ctx) { return ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE); }

    static JSONObject load(Context ctx) {
        try { return new JSONObject(prefs(ctx).getString("data", "{}")); } catch (Exception e) { return new JSONObject(); }
    }

    static void save(Context ctx, JSONObject data) {
        prefs(ctx).edit().putString("data", data.toString()).apply();
        refreshAll(ctx);
    }

    /** Redraws every widget of ours on the home screen. */
    static void refreshAll(Context ctx) {
        AppWidgetManager m = AppWidgetManager.getInstance(ctx);
        for (Class<?> c : new Class<?>[] { DeckWidget.class, TodayWidget.class, AttendanceWidget.class, CountdownWidget.class, NotesWidget.class }) {
            int[] ids = m.getAppWidgetIds(new ComponentName(ctx, c));
            if (ids.length == 0) continue;
            Intent i = new Intent(ctx, c).setAction(AppWidgetManager.ACTION_APPWIDGET_UPDATE).putExtra(AppWidgetManager.EXTRA_APPWIDGET_IDS, ids);
            ctx.sendBroadcast(i);
        }
    }

    /** The app opens on this page next time it comes to the front (a widget asked for it). */
    static void openPage(Context ctx, String page) { prefs(ctx).edit().putString("open", page).apply(); }
    static String takeOpen(Context ctx) {
        String p = prefs(ctx).getString("open", "");
        if (!p.isEmpty()) prefs(ctx).edit().remove("open").apply();
        return p;
    }

    /** One Deck command to the PC (body: act + its fields), off the main thread; a toast says how it went. */
    static void sendDeck(Context ctx, JSONObject body) {
        final Context app = ctx.getApplicationContext();
        new Thread(() -> {
            String said;
            try {
                JSONObject deck = load(app).optJSONObject("deck");
                byte[] key = FileInbox.key(app);
                if (deck == null || key == null || deck.optString("topic").isEmpty()) throw new IllegalStateException("not linked");
                body.put("type", "deck").put("to", deck.optString("id")).put("from", deck.optString("from")).put("name", deck.optString("name"));
                String sealed = seal(key, body.toString());
                byte[] id = new byte[6]; new SecureRandom().nextBytes(id);
                StringBuilder sid = new StringBuilder(); for (byte b : id) sid.append(String.format("%02x", b));
                JSONObject piece = new JSONObject().put("v", 1).put("s", sid.toString()).put("i", 0).put("n", 1).put("d", sealed);
                JSONObject post = new JSONObject().put("topic", deck.optString("topic")).put("message", piece.toString());
                HttpURLConnection c = (HttpURLConnection) new URL("https://ntfy.sh").openConnection();
                c.setConnectTimeout(8000); c.setReadTimeout(8000); c.setDoOutput(true);
                c.setRequestMethod("POST"); c.setRequestProperty("Content-Type", "application/json");
                try (OutputStream o = c.getOutputStream()) { o.write(post.toString().getBytes(StandardCharsets.UTF_8)); }
                int code = c.getResponseCode(); c.disconnect();
                said = code >= 200 && code < 300 ? "Sent to " + deck.optString("pc", "your PC") : code == 429 ? "The relay is busy. Try again in a bit." : "Couldn't reach your PC (" + code + ")";
            } catch (IllegalStateException e) {
                said = "Open PCC once and link your PC in Sync";
            } catch (Exception e) {
                said = "No internet, so your PC didn't hear that";
            }
            final String text = said;
            new Handler(Looper.getMainLooper()).post(() -> Toast.makeText(app, text, Toast.LENGTH_SHORT).show());
        }, "pcc-widget-deck").start();
    }

    private static String seal(byte[] key, String json) throws Exception {
        Deflater d = new Deflater(Deflater.DEFAULT_COMPRESSION, true);   // deflate-raw, like the app's CompressionStream
        d.setInput(json.getBytes(StandardCharsets.UTF_8)); d.finish();
        ByteArrayOutputStream z = new ByteArrayOutputStream(); byte[] buf = new byte[4096];
        while (!d.finished()) { int n = d.deflate(buf); z.write(buf, 0, n); }
        d.end();
        byte[] iv = new byte[12]; new SecureRandom().nextBytes(iv);
        Cipher c = Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(key, "AES"), new GCMParameterSpec(128, iv));
        byte[] body = c.doFinal(z.toByteArray());
        byte[] out = new byte[12 + body.length];
        System.arraycopy(iv, 0, out, 0, 12); System.arraycopy(body, 0, out, 12, body.length);
        return Base64.encodeToString(out, Base64.URL_SAFE | Base64.NO_WRAP | Base64.NO_PADDING);
    }
}
