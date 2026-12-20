// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;

/**
 * After a self update the new version opens the app again (as home app it would start anyway; this is the second way;
 * on an ordinary phone after an update from the PC helper),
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
            // reopen as kiosk, or when the PC helper started this update in the last 15 minutes (an ordinary phone needs
            // "display over other apps" for that, Android blocks the start otherwise)
            android.content.SharedPreferences p = c.getSharedPreferences("guckerl", Context.MODE_PRIVATE);
            long asked = p.getLong(Updater.PREF_REOPEN, 0);
            p.edit().remove(Updater.PREF_REOPEN).apply();
            long age = System.currentTimeMillis() - asked;
            if (Kiosk.isOwner(c) || (age >= 0 && age < 15 * 60 * 1000L)) {
                try {
                    c.startActivity(new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                } catch (RuntimeException ignored) {
                }
            }
        }
    }
}
