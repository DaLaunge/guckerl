// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;

/**
 * After a self update the new version opens the app again (as home app it would start anyway; this is the second way),
 * and the downloaded file is removed. Also receives the result of the install session; a failure changes nothing, the
 * app simply tries again at the next check.
 */
public class UpdateReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        if (Updater.ACTION_RESULT.equals(i.getAction())) {
            int status = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
            if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                // an ordinary phone: Android asks the user to confirm the installation
                @SuppressWarnings("deprecation")
                Intent confirm = i.getParcelableExtra(Intent.EXTRA_INTENT);
                if (confirm != null) {
                    try {
                        c.startActivity(confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                    } catch (RuntimeException ignored) {
                    }
                }
            } else if (status != PackageInstaller.STATUS_SUCCESS && status != PackageInstaller.STATUS_FAILURE_ABORTED
                    && !Kiosk.isOwner(c)) {
                android.widget.Toast.makeText(c, "Update konnte nicht installiert werden", android.widget.Toast.LENGTH_LONG).show();
            }
        } else if (Intent.ACTION_MY_PACKAGE_REPLACED.equals(i.getAction())) {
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
