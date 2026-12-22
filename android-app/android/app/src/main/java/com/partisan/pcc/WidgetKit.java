package com.partisan.pcc;

import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;

/** Small helpers shared by PCC's home-screen widgets (always in Calypso's near-black and moonlight). */
final class WidgetKit {
    static final int INK = 0xFFE9EDF2, MUTED = 0xFF8A93A0, LAMP = 0xFFF2D3A2, ALARM = 0xFFFF7A85;
    private WidgetKit() {}

    /** Opens PCC on a page (today, classes, deck, tasks, messages, more). */
    static PendingIntent open(Context ctx, String page, int req) {
        Intent i = new Intent(ctx, MainActivity.class).putExtra("pcc_page", page)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        return PendingIntent.getActivity(ctx, req, i, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
    }

    /** A broadcast to a widget provider (its buttons). */
    static PendingIntent broadcast(Context ctx, Class<?> to, String action, int req) {
        Intent i = new Intent(ctx, to).setAction(action);
        return PendingIntent.getBroadcast(ctx, req, i, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
    }

    /** A ring: a faint track and the filled part (0..1) in the lamp colour. */
    static Bitmap ring(float frac, int px, int colour) {
        Bitmap b = Bitmap.createBitmap(px, px, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(b);
        float w = px * 0.1f; RectF r = new RectF(w, w, px - w, px - w);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG); p.setStyle(Paint.Style.STROKE); p.setStrokeWidth(w); p.setStrokeCap(Paint.Cap.ROUND);
        p.setColor(0x26E9EDF2); c.drawArc(r, 0, 360, false, p);
        p.setColor(colour); c.drawArc(r, -90, 360 * Math.max(0.02f, Math.min(1, frac)), false, p);
        return b;
    }

    static String days(long n) { return n == 0 ? "Today" : n == 1 ? "Tomorrow" : n < 0 ? (-n) + (n == -1 ? " day late" : " days late") : "In " + n + " days"; }
}
