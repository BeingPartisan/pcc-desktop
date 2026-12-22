package com.partisan.pcc;

import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.Context;
import android.widget.RemoteViews;

import org.json.JSONObject;

/** Attendance (2x2): your lowest subject as a ring and a big number, and the overall. */
public class AttendanceWidget extends AppWidgetProvider {
    @Override
    public void onUpdate(Context ctx, AppWidgetManager m, int[] ids) {
        JSONObject att = WidgetData.load(ctx).optJSONObject("att");
        for (int id : ids) {
            RemoteViews v = new RemoteViews(ctx.getPackageName(), R.layout.widget_att);
            if (att != null) {
                double pct = att.optDouble("pct");
                v.setTextViewText(R.id.w_att_pct, Math.round(pct) + "%");
                v.setTextColor(R.id.w_att_pct, pct < 75 ? WidgetKit.ALARM : WidgetKit.INK);
                v.setTextViewText(R.id.w_att_name, att.optString("name"));
                v.setTextViewText(R.id.w_att_all, "Overall " + Math.round(att.optDouble("overall")) + "%");
                v.setImageViewBitmap(R.id.w_att_ring, WidgetKit.ring((float) ((pct - 50) / 50), 120, pct < 75 ? WidgetKit.ALARM : WidgetKit.INK));
            } else {
                v.setTextViewText(R.id.w_att_pct, "–");
                v.setTextViewText(R.id.w_att_name, "Connect Digiicampus in PCC");
                v.setTextViewText(R.id.w_att_all, "");
                v.setImageViewBitmap(R.id.w_att_ring, WidgetKit.ring(0, 120, WidgetKit.INK));
            }
            v.setOnClickPendingIntent(R.id.w_att_root, WidgetKit.open(ctx, "classes", 30));
            m.updateAppWidget(id, v);
        }
    }
}
