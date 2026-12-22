package com.partisan.pcc;

import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.Context;
import android.widget.RemoteViews;

import org.json.JSONObject;

/** Countdown (2x2): the nearest countdown, in days. The days are worked out from the date, so they stay right. */
public class CountdownWidget extends AppWidgetProvider {
    @Override
    public void onUpdate(Context ctx, AppWidgetManager m, int[] ids) {
        JSONObject cd = WidgetData.load(ctx).optJSONObject("cd");
        for (int id : ids) {
            RemoteViews v = new RemoteViews(ctx.getPackageName(), R.layout.widget_cd);
            if (cd != null) {
                long days = daysUntil(cd.optString("date"));
                v.setTextViewText(R.id.w_cd_n, days <= 0 ? "Today" : String.valueOf(days));
                v.setTextViewText(R.id.w_cd_unit, days <= 0 ? "" : days == 1 ? "day" : "days");
                v.setTextViewText(R.id.w_cd_t, cd.optString("t"));
                v.setTextViewText(R.id.w_cd_when, cd.optString("when"));
            } else {
                v.setTextViewText(R.id.w_cd_n, "–"); v.setTextViewText(R.id.w_cd_unit, "");
                v.setTextViewText(R.id.w_cd_t, "Add a countdown in PCC"); v.setTextViewText(R.id.w_cd_when, "");
            }
            v.setOnClickPendingIntent(R.id.w_cd_root, WidgetKit.open(ctx, "today", 40));
            m.updateAppWidget(id, v);
        }
    }

    static long daysUntil(String ymd) {
        try {
            String[] p = ymd.split("-");
            java.util.Calendar t = java.util.Calendar.getInstance(); t.set(Integer.parseInt(p[0]), Integer.parseInt(p[1]) - 1, Integer.parseInt(p[2]), 0, 0, 0);
            java.util.Calendar n = java.util.Calendar.getInstance(); n.set(java.util.Calendar.HOUR_OF_DAY, 0); n.set(java.util.Calendar.MINUTE, 0); n.set(java.util.Calendar.SECOND, 0);
            return Math.round((t.getTimeInMillis() - n.getTimeInMillis()) / 86400000.0);
        } catch (Exception e) { return 0; }
    }
}
