package com.partisan.pcc;

import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.Context;
import android.content.Intent;
import android.widget.RemoteViews;

import org.json.JSONObject;

/** The Deck on the home screen (4x2): open the Deck, play/pause, next, lock. The buttons go straight to the PC. */
public class DeckWidget extends AppWidgetProvider {
    static final String PLAY = "com.partisan.pcc.deck.PLAY", NEXT = "com.partisan.pcc.deck.NEXT", LOCK = "com.partisan.pcc.deck.LOCK";

    @Override
    public void onUpdate(Context ctx, AppWidgetManager m, int[] ids) {
        JSONObject deck = WidgetData.load(ctx).optJSONObject("deck");
        String pc = deck != null && !deck.optString("pc").isEmpty() ? deck.optString("pc") : "Your PC";
        for (int id : ids) {
            RemoteViews v = new RemoteViews(ctx.getPackageName(), R.layout.widget_deck);
            v.setTextViewText(R.id.w_deck_pc, pc);
            v.setTextViewText(R.id.w_deck_sub, deck != null && !deck.optString("id").isEmpty() ? "Linked by sync" : "Open the Deck once to link");
            v.setOnClickPendingIntent(R.id.w_deck_open, WidgetKit.open(ctx, "deck", 10));
            v.setOnClickPendingIntent(R.id.w_deck_head, WidgetKit.open(ctx, "deck", 11));
            v.setOnClickPendingIntent(R.id.w_deck_play, WidgetKit.broadcast(ctx, DeckWidget.class, PLAY, 12));
            v.setOnClickPendingIntent(R.id.w_deck_next, WidgetKit.broadcast(ctx, DeckWidget.class, NEXT, 13));
            v.setOnClickPendingIntent(R.id.w_deck_lock, WidgetKit.broadcast(ctx, DeckWidget.class, LOCK, 14));
            m.updateAppWidget(id, v);
        }
    }

    @Override
    public void onReceive(Context ctx, Intent intent) {
        super.onReceive(ctx, intent);
        String a = intent.getAction();
        try {
            if (PLAY.equals(a)) WidgetData.sendDeck(ctx, new JSONObject().put("act", "media").put("k", "play"));
            else if (NEXT.equals(a)) WidgetData.sendDeck(ctx, new JSONObject().put("act", "media").put("k", "next"));
            else if (LOCK.equals(a)) WidgetData.sendDeck(ctx, new JSONObject().put("act", "do").put("a", "lock"));
        } catch (Exception ignored) { }
    }
}
