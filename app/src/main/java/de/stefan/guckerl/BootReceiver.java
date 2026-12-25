// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.os.Build;
import android.provider.Settings;

/**
 * Opens Guckerl after the phone has started, when the switch "Beim Hochfahren starten" is on. A kiosk phone does not need
 * this, there Guckerl is the home app. With a PIN or pattern Android sends this broadcast only after the first unlock.
 */
public class BootReceiver extends BroadcastReceiver {
    static final String PREF_BOOT = "boot";
    /** Marks the start after booting, MainActivity then turns the screen on. */
    static final String EXTRA_BOOT = "startedByBoot";

    /** From Android 10 on an app may only open itself from the background when it may "display over other apps". */
    static boolean allowed(Context c) {
        return Build.VERSION.SDK_INT < 29 || Settings.canDrawOverlays(c);
    }

    @Override
    public void onReceive(Context c, Intent i) {
        String action = i.getAction();
        if (!Intent.ACTION_BOOT_COMPLETED.equals(action)
                && !"android.intent.action.QUICKBOOT_POWERON".equals(action)) return;
        if (Kiosk.isOwner(c) || !allowed(c)
                || !c.getSharedPreferences("guckerl", Context.MODE_PRIVATE).getBoolean(PREF_BOOT, false)) return;
        // the same intent as the app icon sends, so that a later tap on the icon finds this screen instead of opening a second one
        Intent start = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
                .setClass(c, MainActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                .putExtra(EXTRA_BOOT, true);
        try {
            c.startActivity(start);
        } catch (RuntimeException ignored) {
        }
    }
}
