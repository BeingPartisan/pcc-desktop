package com.partisan.pcc;

import android.content.Intent;
import android.net.Uri;
import android.util.Base64;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;

/**
 * The PC's Shelf inside the app (window.Capacitor.Plugins.Shelf), over the same Wi-Fi. The address is the
 * island's sharing address (http://ip:port/secret/), from the Deck's hello or the island's QR code.
 *   list({ url })                    -> { files: [{ i, name, size }] }
 *   download({ url, i, name, open }) -> saved to Downloads/PCC (and opened)
 *   upload({ url, name, data })      data = base64; the PC puts it in its phone inbox
 *   text({ url, text })              copied on the PC
 * Plain sockets, like FileInbox: the page can't talk plain http, and the PC must be on this phone's network.
 */
@CapacitorPlugin(name = "Shelf")
public class ShelfPlugin extends Plugin {

    private static final class Reply { int status; byte[] body; }

    private static Reply http(String method, String address, byte[] body) throws Exception {
        URL u = new URL(address);
        if (!FileInbox.onMyNetwork(u.getHost())) throw new SecurityException("That PC isn't on this phone's Wi-Fi");
        try (Socket s = new Socket()) {
            s.connect(new InetSocketAddress(u.getHost(), u.getPort() > 0 ? u.getPort() : 80), 6000);
            s.setSoTimeout(60000);
            OutputStream o = s.getOutputStream();
            String head = method + " " + u.getFile() + " HTTP/1.1\r\nHost: " + u.getHost() + "\r\nConnection: close\r\n"
                + (body != null ? "Content-Type: application/octet-stream\r\nContent-Length: " + body.length + "\r\n" : "") + "\r\n";
            o.write(head.getBytes(StandardCharsets.US_ASCII));
            if (body != null) o.write(body);
            o.flush();
            InputStream in = s.getInputStream();
            Reply r = new Reply();
            String status = FileInbox.readLine(in);
            String[] p = status.split(" ");
            r.status = p.length > 1 ? Integer.parseInt(p[1]) : 0;
            long length = -1;
            for (String h = FileInbox.readLine(in); !h.isEmpty(); h = FileInbox.readLine(in)) {
                int i = h.indexOf(':');
                if (i > 0 && h.substring(0, i).trim().equalsIgnoreCase("content-length")) length = Long.parseLong(h.substring(i + 1).trim());
            }
            ByteArrayOutputStream b = new ByteArrayOutputStream(); byte[] buf = new byte[8192]; int n; long got = 0;
            while ((length < 0 || got < length) && (n = in.read(buf)) > 0) { b.write(buf, 0, n); got += n; if (got > 2_000_000) break; }
            r.body = b.toByteArray();
            return r;
        }
    }

    private void background(PluginCall call, Runnable job) { new Thread(job, "pcc-shelf").start(); }

    @PluginMethod
    public void list(PluginCall call) {
        String url = call.getString("url", "");
        background(call, () -> {
            try {
                Reply r = http("GET", url + "files.json", null);
                if (r.status != 200) { call.reject(r.status == 404 ? "gone" : "PC said " + r.status); return; }
                call.resolve(new JSObject().put("files", new org.json.JSONArray(new String(r.body, StandardCharsets.UTF_8))));
            } catch (Exception e) { call.reject(e.getMessage() == null ? "couldn't reach your PC" : e.getMessage()); }
        });
    }

    @PluginMethod
    public void download(PluginCall call) {
        String url = call.getString("url", ""), name = call.getString("name", "file");
        int i = call.getInt("i", 0); boolean open = call.getBoolean("open", true);
        background(call, () -> {
            try {
                URL u = new URL(url + "file/" + i);
                if (!FileInbox.onMyNetwork(u.getHost())) throw new SecurityException("That PC isn't on this phone's Wi-Fi");
                Uri saved;
                try (Socket s = new Socket()) {
                    s.connect(new InetSocketAddress(u.getHost(), u.getPort()), 6000); s.setSoTimeout(60000);
                    OutputStream o = s.getOutputStream();
                    o.write(("GET " + u.getFile() + " HTTP/1.1\r\nHost: " + u.getHost() + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII)); o.flush();
                    InputStream in = s.getInputStream();
                    String status = FileInbox.readLine(in);
                    if (!status.matches("HTTP/1\\.[01] 200.*")) throw new IllegalStateException("PC said " + status);
                    long length = -1;
                    for (String h = FileInbox.readLine(in); !h.isEmpty(); h = FileInbox.readLine(in)) {
                        int k = h.indexOf(':');
                        if (k > 0 && h.substring(0, k).trim().equalsIgnoreCase("content-length")) length = Long.parseLong(h.substring(k + 1).trim());
                    }
                    saved = FileInbox.saveStream(getContext(), name, in, length);
                }
                if (open && saved != null) {
                    Intent v = new Intent(Intent.ACTION_VIEW).setDataAndType(saved, getContext().getContentResolver().getType(saved))
                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_ACTIVITY_NEW_TASK);
                    try { getContext().startActivity(v); } catch (Exception ignored) { }
                }
                call.resolve(new JSObject().put("ok", true));
            } catch (Exception e) { call.reject(e.getMessage() == null ? "couldn't download it" : e.getMessage()); }
        });
    }

    @PluginMethod
    public void upload(PluginCall call) {
        String url = call.getString("url", ""), name = call.getString("name", "file"), data = call.getString("data", "");
        background(call, () -> {
            try {
                Reply r = http("POST", url + "upload?name=" + URLEncoder.encode(name, "UTF-8"), Base64.decode(data, Base64.DEFAULT));
                if (r.status == 200) call.resolve(); else call.reject("PC said " + r.status);
            } catch (Exception e) { call.reject(e.getMessage() == null ? "couldn't send it" : e.getMessage()); }
        });
    }

    @PluginMethod
    public void text(PluginCall call) {
        String url = call.getString("url", ""), text = call.getString("text", "");
        background(call, () -> {
            try {
                Reply r = http("POST", url + "text", text.getBytes(StandardCharsets.UTF_8));
                if (r.status == 200) call.resolve(); else call.reject("PC said " + r.status);
            } catch (Exception e) { call.reject(e.getMessage() == null ? "couldn't send it" : e.getMessage()); }
        });
    }
}
