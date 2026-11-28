// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/**
 * Emergency exit from the PC: gives up the kiosk without any touch on the phone. The manifest protects it with the DUMP
 * permission, so only adb (and the system) can call it:
 * {@code adb shell am broadcast -n de.stefan.guckerl/.KioskReleaseReceiver}
 */
public class KioskReleaseReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        String result = !Kiosk.isOwner(c) ? "KIOSK_NOT_ACTIVE" : (Kiosk.release(c) ? "KIOSK_RELEASED" : "KIOSK_FAILED");
        if (isOrderedBroadcast()) setResultData(result);
    }
}
