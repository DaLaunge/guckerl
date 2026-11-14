// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/**
 * After a self update the new version opens the app again (as home app it would start anyway; this is the second way),
 * and the downloaded file is removed. Also receives the result of the install session; a failure changes nothing, the
 * app simply tries again at the next check.
 */
public class UpdateReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        if (Intent.ACTION_MY_PACKAGE_REPLACED.equals(i.getAction())) {
            new java.io.File(c.getCacheDir(), "update.apk").delete();
            if (Kiosk.isOwner(c)) {
                try {
                    c.startActivity(new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                } catch (RuntimeException ignored) {
                }
            }
        }
    }
}
