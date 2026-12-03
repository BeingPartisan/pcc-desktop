package com.partisan.pcc;

import android.content.Context;
import android.util.Base64;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

import java.io.File;
import java.io.FileOutputStream;
import java.util.UUID;

/**
 * Sounds and actions for the app's pages (window.Capacitor.Plugins.Sounds):
 *   configure({ on, volume, quiet, rules })  saves the rules for PowerService and starts or
 *                                            stops it (it runs only while a charger/battery rule is on)
 *   saveFile({ name, data })  -> { id, path }  keeps an audio file of your own (data: base64)
 *   removeFile({ path })
 *   alert({ text })           a "PCC" notification for a rule that asks for one
 *   event 'power' { trigger, confetti }  a charger/battery rule just ran (sound already played)
 */
@CapacitorPlugin(name = "Sounds")
public class SoundsPlugin extends Plugin {
    private static SoundsPlugin live;

    @Override
    public void load() { live = this; }

    static void emitPower(String trigger, boolean confetti) {
        if (live == null) return;
        JSObject o = new JSObject();
        o.put("trigger", trigger);
        o.put("confetti", confetti);
        live.notifyListeners("power", o);
    }

    @PluginMethod
    public void configure(PluginCall call) {
        Context ctx = getContext();
        ctx.getSharedPreferences(PowerService.PREFS, Context.MODE_PRIVATE).edit()
                .putBoolean("on", call.getBoolean("on", true))
                .putInt("volume", call.getInt("volume", 70))
                .putBoolean("quiet", call.getBoolean("quiet", true))
                .putString("rules", call.getArray("rules").toString())
                .apply();
        PowerService.sync(ctx);
        JSObject r = new JSObject();
        r.put("watching", PowerService.needed(ctx));
        call.resolve(r);
    }

    @PluginMethod
    public void saveFile(PluginCall call) {
        String data = call.getString("data", "");
        String name = call.getString("name", "sound");
        String ext = name.contains(".") ? name.substring(name.lastIndexOf('.')).replaceAll("[^A-Za-z0-9.]", "") : ".audio";
        try {
            File dir = new File(getContext().getFilesDir(), "sounds");
            dir.mkdirs();
            String id = UUID.randomUUID().toString().substring(0, 12);
            File f = new File(dir, id + ext);
            try (FileOutputStream out = new FileOutputStream(f)) { out.write(Base64.decode(data, Base64.DEFAULT)); }
            JSObject r = new JSObject();
            r.put("id", id);
            r.put("path", f.getAbsolutePath());
            call.resolve(r);
        } catch (Exception e) { call.reject("Couldn't save that file"); }
    }

    @PluginMethod
    public void removeFile(PluginCall call) {
        String path = call.getString("path", "");
        File dir = new File(getContext().getFilesDir(), "sounds");
        File f = new File(path);
        // Only files PCC saved itself.
        if (f.getParentFile() != null && f.getParentFile().getAbsolutePath().equals(dir.getAbsolutePath())) f.delete();
        call.resolve();
    }

    @PluginMethod
    public void alert(PluginCall call) {
        PowerService.notifyAlert(getContext(), call.getString("text", "PCC"));
        call.resolve();
    }
}
