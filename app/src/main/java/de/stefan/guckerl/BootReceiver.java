package de.stefan.guckerl;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.provider.Settings;

/**
 * Opens Guckerl after the phone has started (and after an update of the app), when the switch in the menu is on.
 * Android only lets an app open itself from the background when it may "display over other apps".
 */
public class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        String action = intent == null ? null : intent.getAction();
        if (!Intent.ACTION_BOOT_COMPLETED.equals(action)
                && !"android.intent.action.QUICKBOOT_POWERON".equals(action)
                && !Intent.ACTION_MY_PACKAGE_REPLACED.equals(action)) {
            return;
        }
        SharedPreferences prefs = context.getSharedPreferences("guckerl", Context.MODE_PRIVATE);
        if (!prefs.getBoolean("boot", false) || !Settings.canDrawOverlays(context)) return;
        Intent start = new Intent(context, MainActivity.class);
        start.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        try {
            context.startActivity(start);
        } catch (Exception ignored) {
            // Android refused: nothing more we can do
        }
    }
}
