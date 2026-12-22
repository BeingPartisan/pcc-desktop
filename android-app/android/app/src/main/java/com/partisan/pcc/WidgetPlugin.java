package com.partisan.pcc;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

import org.json.JSONObject;

/**
 * The home-screen widgets' side of the app (window.Capacitor.Plugins.Widgets):
 *   update({ data })  what the widgets show (WidgetData), sent when the app draws and something changed
 *   takeOpen()        { page }: a widget asked PCC to open on this page ('' if none)
 */
@CapacitorPlugin(name = "Widgets")
public class WidgetPlugin extends Plugin {
    @PluginMethod
    public void update(PluginCall call) {
        try { WidgetData.save(getContext(), new JSONObject(call.getObject("data", new JSObject()).toString())); call.resolve(); }
        catch (Exception e) { call.reject(e.getMessage()); }
    }

    @PluginMethod
    public void takeOpen(PluginCall call) {
        String page = WidgetData.takeOpen(getContext());
        if (page.isEmpty() && getActivity() != null && getActivity().getIntent() != null) {
            String extra = getActivity().getIntent().getStringExtra("pcc_page");
            if (extra != null) { page = extra; getActivity().getIntent().removeExtra("pcc_page"); }
        }
        call.resolve(new JSObject().put("page", page));
    }
}
