package com.partisan.pcc;

import android.content.Context;
import android.content.Intent;
import android.view.View;
import android.widget.RemoteViews;
import android.widget.RemoteViewsService;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** The rows of the Notes & deadlines widget: a "Deadlines" heading and its rows, then "Notes" and its rows. */
public class NotesWidgetService extends RemoteViewsService {
    @Override
    public RemoteViewsFactory onGetViewFactory(Intent intent) { return new Rows(getApplicationContext()); }

    static final class Row { final boolean head; final String t, sub, page; final boolean hot, due;
        Row(boolean head, String t, String sub, String page, boolean hot, boolean due) { this.head = head; this.t = t; this.sub = sub; this.page = page; this.hot = hot; this.due = due; } }

    static final class Rows implements RemoteViewsFactory {
        private final Context ctx; private final List<Row> rows = new ArrayList<>();
        Rows(Context ctx) { this.ctx = ctx; }
        @Override public void onCreate() { }
        @Override public void onDestroy() { rows.clear(); }
        @Override public void onDataSetChanged() {
            rows.clear();
            JSONObject d = WidgetData.load(ctx);
            JSONArray dues = d.optJSONArray("dues"), notes = d.optJSONArray("notes");
            if (dues != null && dues.length() > 0) {
                rows.add(new Row(true, "Deadlines", "", "tasks", false, false));
                for (int i = 0; i < dues.length(); i++) { JSONObject x = dues.optJSONObject(i); if (x == null) continue;
                    long n = x.optLong("n"); rows.add(new Row(false, x.optString("t"), WidgetKit.days(n), "tasks", n <= 1, true)); }
            }
            if (notes != null && notes.length() > 0) {
                rows.add(new Row(true, "Notes", "", "notes", false, false));
                for (int i = 0; i < notes.length(); i++) { JSONObject x = notes.optJSONObject(i); if (x == null) continue;
                    String t = x.optString("t"), b = x.optString("b").replace('\n', ' ').trim();
                    rows.add(new Row(false, t.isEmpty() ? (b.isEmpty() ? "Untitled" : b) : t, t.isEmpty() ? "" : b, "note:" + x.optString("id"), false, false)); }
            }
        }
        @Override public int getCount() { return rows.size(); }
        @Override public RemoteViews getViewAt(int i) {
            if (i >= rows.size()) return null;
            Row r = rows.get(i);
            RemoteViews v = new RemoteViews(ctx.getPackageName(), r.head ? R.layout.widget_notes_head : R.layout.widget_notes_row);
            if (r.head) v.setTextViewText(R.id.w_nh_t, r.t);
            else {
                v.setTextViewText(R.id.w_nr_t, r.t);
                v.setTextViewText(R.id.w_nr_s, r.sub);
                v.setViewVisibility(R.id.w_nr_s, r.sub.isEmpty() ? View.GONE : View.VISIBLE);
                v.setTextColor(R.id.w_nr_s, r.hot ? WidgetKit.LAMP : WidgetKit.MUTED);
                v.setViewVisibility(R.id.w_nr_dot, r.due ? View.VISIBLE : View.GONE);
            }
            v.setOnClickFillInIntent(r.head ? R.id.w_nh_root : R.id.w_nr_root, new Intent().putExtra("pcc_page", r.page));
            return v;
        }
        @Override public RemoteViews getLoadingView() { return null; }
        @Override public int getViewTypeCount() { return 2; }
        @Override public long getItemId(int i) { return i; }
        @Override public boolean hasStableIds() { return false; }
    }
}
