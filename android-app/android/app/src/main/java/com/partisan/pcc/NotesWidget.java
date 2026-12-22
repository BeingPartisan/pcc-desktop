package com.partisan.pcc;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.widget.RemoteViews;

/**
 * Notes & deadlines (4x3, resizable): a scrolling list of upcoming deadlines and your latest notes
 * (NotesWidgetService), with + Deadline and + Note. Tapping an item opens it in PCC.
 */
public class NotesWidget extends AppWidgetProvider {
    @Override
    public void onUpdate(Context ctx, AppWidgetManager m, int[] ids) {
        for (int id : ids) {
            RemoteViews v = new RemoteViews(ctx.getPackageName(), R.layout.widget_notes);
            Intent svc = new Intent(ctx, NotesWidgetService.class).putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id);
            svc.setData(Uri.parse(svc.toUri(Intent.URI_INTENT_SCHEME)));   // one list per widget
            v.setRemoteAdapter(R.id.w_notes_list, svc);
            v.setEmptyView(R.id.w_notes_list, R.id.w_notes_empty);
            // each row fills in which page to open (a note, or Plan)
            Intent tap = new Intent(ctx, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
            v.setPendingIntentTemplate(R.id.w_notes_list, PendingIntent.getActivity(ctx, 50, tap, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_MUTABLE));
            v.setOnClickPendingIntent(R.id.w_notes_add_note, WidgetKit.open(ctx, "new-note", 51));
            v.setOnClickPendingIntent(R.id.w_notes_add_due, WidgetKit.open(ctx, "new-due", 52));
            v.setOnClickPendingIntent(R.id.w_notes_head, WidgetKit.open(ctx, "tasks", 53));
            m.updateAppWidget(id, v);
        }
        m.notifyAppWidgetViewDataChanged(ids, R.id.w_notes_list);
    }
}
