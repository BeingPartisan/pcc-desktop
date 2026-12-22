package com.partisan.pcc;

import android.content.Intent;
import android.os.Bundle;

import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    @Override
    public void onCreate(Bundle savedInstanceState) {
        // PCC's own native pieces, available to the pages as window.Capacitor.Plugins.<name>
        registerPlugin(CampusPlugin.class);
        registerPlugin(IslandPlugin.class);
        registerPlugin(MessagesPlugin.class);
        registerPlugin(MailPlugin.class);
        registerPlugin(SoundsPlugin.class);
        registerPlugin(ScannerPlugin.class);
        registerPlugin(ListenPlugin.class);
        registerPlugin(DeckPlugin.class);
        registerPlugin(WidgetPlugin.class);
        registerPlugin(ShelfPlugin.class);
        super.onCreate(savedInstanceState);
        shelfLink(getIntent());
        ListenService.sync(this);   // (re)start listening in the background, if it's on
    }

    // A home-screen widget opened PCC on a page while it was already running: the page picks it up (Widgets.takeOpen).
    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        String page = intent.getStringExtra("pcc_page");
        if (page != null) WidgetData.openPage(this, page);
        shelfLink(intent);
    }

    // "Open in PCC" on the island's phone page: pcc://shelf?u=<the sharing address> opens Deck > Shelf.
    private void shelfLink(Intent intent) {
        android.net.Uri d = intent == null ? null : intent.getData();
        if (d != null && "pcc".equals(d.getScheme()) && "shelf".equals(d.getHost()) && d.getQueryParameter("u") != null) WidgetData.openPage(this, "shelf:" + d.getQueryParameter("u"));
    }

    /** Whether the app is on screen (the background check then leaves messages to it). */
    static volatile boolean visible;

    @Override
    public void onResume() {
        super.onResume();
        visible = true;
        // Files from your PC (Send to phone): check whenever PCC comes to the front, listening or not.
        final android.content.Context app = getApplicationContext();
        new Thread(() -> FileInbox.catchUp(app), "pcc-files").start();
    }

    @Override
    public void onPause() { visible = false; super.onPause(); }
}
