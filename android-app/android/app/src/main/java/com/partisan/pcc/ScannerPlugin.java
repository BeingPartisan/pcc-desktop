package com.partisan.pcc;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.google.mlkit.vision.barcode.common.Barcode;
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions;
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning;

/**
 * Scanning a QR code (window.Capacitor.Plugins.Scanner), for linking this phone
 * to PCC on a computer (Settings › Sync devices › Link a phone).
 *   scan() -> { text } or { canceled: true }
 * Google's code scanner: free, runs on the phone, and needs no camera permission
 * for PCC (Google Play services shows the camera and hands back only the code).
 */
@CapacitorPlugin(name = "Scanner")
public class ScannerPlugin extends Plugin {
    @PluginMethod
    public void scan(PluginCall call) {
        GmsBarcodeScannerOptions options = new GmsBarcodeScannerOptions.Builder()
                .setBarcodeFormats(Barcode.FORMAT_QR_CODE)
                .build();
        GmsBarcodeScanning.getClient(getActivity(), options).startScan()
                .addOnSuccessListener(barcode -> {
                    JSObject r = new JSObject();
                    r.put("text", barcode.getRawValue() == null ? "" : barcode.getRawValue());
                    call.resolve(r);
                })
                .addOnCanceledListener(() -> {
                    JSObject r = new JSObject();
                    r.put("canceled", true);
                    call.resolve(r);
                })
                .addOnFailureListener(e -> call.reject(e.getMessage() == null ? "Scanner unavailable" : e.getMessage()));
    }
}
