package com.partisan.pcc;

import android.app.AlarmManager;
import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;
import android.view.View;
import android.widget.RemoteViews;

import org.json.JSONArray;
import org.json.JSONObject;

/**
 * Today (4x2): a ring and a live countdown to the next class (or to the end of the one on now), with its
 * room, and the next deadline. The countdown ticks by itself (a Chronometer); an alarm redraws it when a
 * class starts or ends.
 */
public class TodayWidget extends AppWidgetProvider {
    @Override
    public void onUpdate(Context ctx, AppWidgetManager m, int[] ids) {
        JSONObject d = WidgetData.load(ctx);
        JSONArray cls = d.optJSONArray("classes");
        long now = System.currentTimeMillis(), wake = 0;
        JSONObject on = null, next = null;
        if (cls != null) for (int i = 0; i < cls.length(); i++) {
            JSONObject c = cls.optJSONObject(i); if (c == null) continue;
            long a = c.optLong("a"), b = c.optLong("b");
            if (a <= now && now < b && on == null) on = c;
            else if (a > now && next == null) next = c;
        }
        for (int id : ids) {
            RemoteViews v = new RemoteViews(ctx.getPackageName(), R.layout.widget_today);
            JSONObject show = on != null ? on : next;
            if (show != null) {
                boolean isOn = show == on;
                long a = show.optLong("a"), b = show.optLong("b"), target = isOn ? b : a;
                v.setTextViewText(R.id.w_today_k, isOn ? "On now, ends in" : sameDay(a, now) ? "Next class in" : "Tomorrow, in");   // the countdown sits under it, big
                v.setTextViewText(R.id.w_today_t, show.optString("s"));
                v.setTextViewText(R.id.w_today_r, show.optString("r"));
                v.setViewVisibility(R.id.w_today_count, View.VISIBLE);
                v.setChronometer(R.id.w_today_count, SystemClock.elapsedRealtime() + (target - now), null, true);
                v.setChronometerCountDown(R.id.w_today_count, true);
                float frac = isOn ? (float) (now - a) / Math.max(1, b - a) : 1f - Math.min(1f, (a - now) / 3600000f);
                v.setImageViewBitmap(R.id.w_today_ring, WidgetKit.ring(frac, 160, WidgetKit.LAMP));
                wake = target;
            } else {
                v.setTextViewText(R.id.w_today_k, "Classes");
                v.setTextViewText(R.id.w_today_t, cls == null ? "Open PCC once" : "No more classes today");
                v.setTextViewText(R.id.w_today_r, "");
                v.setViewVisibility(R.id.w_today_count, View.GONE);
                v.setImageViewBitmap(R.id.w_today_ring, WidgetKit.ring(1, 160, 0x66E9EDF2));
            }
            JSONObject due = d.optJSONObject("due");
            v.setTextViewText(R.id.w_today_due, due == null ? "No deadlines coming up" : due.optString("t"));
            v.setTextViewText(R.id.w_today_due_when, due == null ? "" : WidgetKit.days(due.optLong("n")));
            v.setTextColor(R.id.w_today_due_when, due != null && due.optLong("n") <= 0 ? WidgetKit.LAMP : WidgetKit.MUTED);
            v.setOnClickPendingIntent(R.id.w_today_root, WidgetKit.open(ctx, "today", 20));
            m.updateAppWidget(id, v);
        }
        schedule(ctx, wake);
    }

    private static boolean sameDay(long a, long b) {
        java.util.Calendar x = java.util.Calendar.getInstance(), y = java.util.Calendar.getInstance();
        x.setTimeInMillis(a); y.setTimeInMillis(b);
        return x.get(java.util.Calendar.YEAR) == y.get(java.util.Calendar.YEAR) && x.get(java.util.Calendar.DAY_OF_YEAR) == y.get(java.util.Calendar.DAY_OF_YEAR);
    }

    // Redraw when the class starts or ends (inexact is fine: the countdown itself keeps ticking).
    private static void schedule(Context ctx, long at) {
        AlarmManager am = (AlarmManager) ctx.getSystemService(Context.ALARM_SERVICE);
        int[] ids = AppWidgetManager.getInstance(ctx).getAppWidgetIds(new ComponentName(ctx, TodayWidget.class));
        Intent i = new Intent(ctx, TodayWidget.class).setAction(AppWidgetManager.ACTION_APPWIDGET_UPDATE).putExtra(AppWidgetManager.EXTRA_APPWIDGET_IDS, ids);
        PendingIntent p = PendingIntent.getBroadcast(ctx, 21, i, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        am.cancel(p);
        if (at > System.currentTimeMillis() && ids.length > 0) am.set(AlarmManager.RTC, at + 1000, p);
    }
}
