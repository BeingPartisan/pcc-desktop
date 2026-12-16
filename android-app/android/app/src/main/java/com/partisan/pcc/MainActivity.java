package com.partisan.pcc;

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
        super.onCreate(savedInstanceState);
        ListenService.sync(this);   // (re)start listening in the background, if it's on
    }

    /** Whether the app is on screen (the background check then leaves messages to it). */
    static volatile boolean visible;

    @Override
    public void onResume() { super.onResume(); visible = true; }

    @Override
    public void onPause() { visible = false; super.onPause(); }
}
