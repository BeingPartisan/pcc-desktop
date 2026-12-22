package com.partisan.pcc;

import android.util.Base64;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * The Deck's live link to the PC over the same Wi-Fi (window.Capacitor.Plugins.Deck):
 *   connect({ url })  a ws:// address the PC sent, sealed, through sync
 *   send({ text })    one message (trackpad moves, clicks, keys...)
 *   close()
 * Events: "message" { text } from the PC (what's playing), "state" { open }.
 *
 * A tiny WebSocket client on a plain socket: the app's page is https://localhost, and a page there
 * isn't allowed to open an unencrypted ws:// connection, but the app itself may.
 */
@CapacitorPlugin(name = "Deck")
public class DeckPlugin extends Plugin {

    private final ExecutorService writer = Executors.newSingleThreadExecutor();
    private final SecureRandom random = new SecureRandom();
    private Socket socket;
    private OutputStream out;
    private int generation;

    @PluginMethod
    public void connect(PluginCall call) {
        final String url = call.getString("url", "");
        new Thread(() -> {
            int mine;
            synchronized (this) { closeNow(); mine = ++generation; }
            try {
                URI u = new URI(url);
                if (!"ws".equals(u.getScheme()) || u.getHost() == null) throw new IOException("not a ws address");
                Socket s = new Socket();
                s.setTcpNoDelay(true);
                s.connect(new InetSocketAddress(u.getHost(), u.getPort() > 0 ? u.getPort() : 80), 3000);
                s.setSoTimeout(5000);
                byte[] k = new byte[16]; random.nextBytes(k);
                String key = Base64.encodeToString(k, Base64.NO_WRAP);
                String path = (u.getRawPath() == null || u.getRawPath().isEmpty()) ? "/" : u.getRawPath();
                String head = "GET " + path + " HTTP/1.1\r\nHost: " + u.getHost() + ":" + u.getPort() + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                        + "Sec-WebSocket-Key: " + key + "\r\nSec-WebSocket-Version: 13\r\n\r\n";
                OutputStream o = s.getOutputStream();
                o.write(head.getBytes(StandardCharsets.US_ASCII)); o.flush();
                InputStream in = s.getInputStream();
                String reply = readHead(in);
                if (!reply.startsWith("HTTP/1.1 101")) { s.close(); throw new IOException("the PC said no"); }
                s.setSoTimeout(0);
                synchronized (this) {
                    if (mine != generation) { s.close(); return; }
                    socket = s; out = o;
                }
                call.resolve(new JSObject().put("ok", true));
                state(true);
                readLoop(s, in);
            } catch (Exception e) {
                call.reject(e.getMessage() == null ? "couldn't connect" : e.getMessage());
            }
        }, "pcc-deck").start();
    }

    @PluginMethod
    public void send(PluginCall call) {
        final byte[] data = call.getString("text", "").getBytes(StandardCharsets.UTF_8);
        writer.execute(() -> {
            OutputStream o; synchronized (this) { o = out; }
            if (o == null) return;
            try { o.write(frame(data)); o.flush(); }
            catch (IOException e) { synchronized (this) { closeNow(); } state(false); }
        });
        call.resolve();
    }

    @PluginMethod
    public void close(PluginCall call) {
        boolean was;
        synchronized (this) { was = socket != null; generation++; closeNow(); }
        if (was) state(false);
        call.resolve();
    }

    private void closeNow() {
        if (socket != null) try { socket.close(); } catch (IOException ignored) { }
        socket = null; out = null;
    }

    private void state(boolean open) { notifyListeners("state", new JSObject().put("open", open)); }

    // A client's frames are masked; text only, final.
    private byte[] frame(byte[] data) {
        ByteArrayOutputStream f = new ByteArrayOutputStream(data.length + 14);
        f.write(0x81);
        if (data.length < 126) f.write(0x80 | data.length);
        else { f.write(0x80 | 126); f.write((data.length >> 8) & 0xFF); f.write(data.length & 0xFF); }
        byte[] mask = new byte[4]; random.nextBytes(mask);
        f.write(mask, 0, 4);
        for (int i = 0; i < data.length; i++) f.write(data[i] ^ mask[i % 4]);
        return f.toByteArray();
    }

    private void readLoop(Socket s, InputStream in) {
        ByteArrayOutputStream msg = new ByteArrayOutputStream();
        try {
            while (true) {
                int b0 = in.read(), b1 = in.read();
                if (b0 < 0 || b1 < 0) break;
                int op = b0 & 0x0F; boolean fin = (b0 & 0x80) != 0;
                long len = b1 & 0x7F;
                if (len == 126) len = (in.read() << 8) | in.read();
                else if (len == 127) { len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | in.read(); }
                if (len < 0 || len > 256 * 1024) break;
                byte[] data = new byte[(int) len];
                int got = 0;
                while (got < len) { int n = in.read(data, got, (int) len - got); if (n < 0) throw new IOException("closed"); got += n; }
                if (op == 8) break;
                if (op == 1 || op == 0) {
                    msg.write(data, 0, data.length);
                    if (fin) { notifyListeners("message", new JSObject().put("text", msg.toString("UTF-8"))); msg.reset(); }
                }
            }
        } catch (IOException ignored) { }
        boolean current;
        synchronized (this) { current = socket == s; if (current) closeNow(); }
        if (current) state(false);
    }

    private static String readHead(InputStream in) throws IOException {
        ByteArrayOutputStream h = new ByteArrayOutputStream();
        int last4 = 0;
        while (h.size() < 8192) {
            int b = in.read();
            if (b < 0) break;
            h.write(b);
            last4 = (last4 << 8) | b;
            if (last4 == 0x0D0A0D0A) break;
        }
        return h.toString("US-ASCII");
    }
}
