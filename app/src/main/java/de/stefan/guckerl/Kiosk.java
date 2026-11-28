// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) DaLaunge
package de.stefan.guckerl;

import android.Manifest;
import android.app.Activity;
import android.app.ActivityManager;
import android.app.admin.DevicePolicyManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.os.BatteryManager;
import android.os.Build;
import android.provider.Settings;

/**
 * Kiosk mode for a phone that does nothing but serve as a webcam. It only takes effect when Guckerl is device owner;
 * on every other phone all methods do nothing and the app behaves as before.
 */
final class Kiosk {
    private Kiosk() {
    }

    static ComponentName admin(Context c) {
        return new ComponentName(c, GuckerlAdmin.class);
    }

    static DevicePolicyManager dpm(Context c) {
        return (DevicePolicyManager) c.getSystemService(Context.DEVICE_POLICY_SERVICE);
    }

    static boolean isOwner(Context c) {
        try {
            return dpm(c).isDeviceOwnerApp(c.getPackageName());
        } catch (RuntimeException e) {
            return false;
        }
    }

    /**
     * Sets up the policies (idempotent, cheap). Every step may fail on its own. Pinning is separate, see lock(): it must
     * not happen while the screen is still turning.
     */
    static void apply(Activity a) {
        if (!isOwner(a)) return;
        DevicePolicyManager d = dpm(a);
        ComponentName admin = admin(a);
        String pkg = a.getPackageName();
        try {
            d.setLockTaskPackages(admin, new String[]{pkg});
            if (Build.VERSION.SDK_INT >= 28) d.setLockTaskFeatures(admin, DevicePolicyManager.LOCK_TASK_FEATURE_NONE);
        } catch (RuntimeException ignored) {
        }
        try {
            ComponentName alias = new ComponentName(a, "de.stefan.guckerl.KioskHome");
            a.getPackageManager().setComponentEnabledSetting(alias,
                    PackageManager.COMPONENT_ENABLED_STATE_ENABLED, PackageManager.DONT_KILL_APP);
            IntentFilter home = new IntentFilter(Intent.ACTION_MAIN);
            home.addCategory(Intent.CATEGORY_HOME);
            home.addCategory(Intent.CATEGORY_DEFAULT);
            d.addPersistentPreferredActivity(admin, home, alias);
        } catch (RuntimeException ignored) {
        }
        try {
            d.setKeyguardDisabled(admin, true);
            d.setStatusBarDisabled(admin, true);
        } catch (RuntimeException ignored) {
        }
        try {
            // stay on while plugged in (AC | USB | wireless)
            d.setGlobalSetting(admin, Settings.Global.STAY_ON_WHILE_PLUGGED_IN,
                    Integer.toString(BatteryManager.BATTERY_PLUGGED_AC | BatteryManager.BATTERY_PLUGGED_USB
                            | BatteryManager.BATTERY_PLUGGED_WIRELESS));
        } catch (RuntimeException ignored) {
        }
        try {
            d.setPermissionPolicy(admin, DevicePolicyManager.PERMISSION_POLICY_AUTO_GRANT);
            for (String p : new String[]{Manifest.permission.CAMERA, Manifest.permission.RECORD_AUDIO}) {
                d.setPermissionGrantState(admin, pkg, p, DevicePolicyManager.PERMISSION_GRANT_STATE_GRANTED);
            }
        } catch (RuntimeException ignored) {
        }
    }

    /**
     * Pins the activity (lock task mode). Called a few seconds after the app came to the front: when it is started from
     * a portrait screen (after an update, after the setup), Android turns the screen only when the start animation is
     * over, and pinning during that time left the screen in portrait with only a square of it reacting to touch
     * (seen on a Galaxy S21 5G).
     */
    static void lock(Activity a) {
        try {
            ActivityManager am = (ActivityManager) a.getSystemService(Context.ACTIVITY_SERVICE);
            if (am.getLockTaskModeState() == ActivityManager.LOCK_TASK_MODE_NONE) a.startLockTask();
        } catch (RuntimeException ignored) {
        }
    }

    /** Restarts the phone. Android allows this to a device owner only. */
    static boolean reboot(Context c) {
        if (!isOwner(c)) return false;
        try {
            dpm(c).reboot(admin(c));
            return true;
        } catch (RuntimeException e) {   // for example during a phone call
            return false;
        }
    }

    /** Emergency exit: leaves the pinned mode and opens the system settings. */
    static void leave(Activity a) {
        try {
            a.stopLockTask();
        } catch (RuntimeException ignored) {
        }
        try {
            if (isOwner(a)) dpm(a).setStatusBarDisabled(admin(a), false);
        } catch (RuntimeException ignored) {
        }
        a.startActivity(new Intent(Settings.ACTION_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    /**
     * Removes device owner status and all policies that were set; the phone is an ordinary phone again. Called from the
     * dialog on the phone (with the activity) and from KioskReleaseReceiver, the emergency exit from the PC.
     */
    static boolean release(Context c) {
        if (!isOwner(c)) return false;
        DevicePolicyManager d = dpm(c);
        ComponentName admin = admin(c);
        if (c instanceof Activity) {
            try {
                ((Activity) c).stopLockTask();
            } catch (RuntimeException ignored) {
            }
        }
        try {
            d.setLockTaskPackages(admin, new String[0]);   // also ends a running lock task mode
        } catch (RuntimeException ignored) {
        }
        try {
            d.clearPackagePersistentPreferredActivities(admin, c.getPackageName());
            c.getPackageManager().setComponentEnabledSetting(new ComponentName(c, "de.stefan.guckerl.KioskHome"),
                    PackageManager.COMPONENT_ENABLED_STATE_DISABLED, PackageManager.DONT_KILL_APP);
            d.setKeyguardDisabled(admin, false);
            d.setStatusBarDisabled(admin, false);
            d.setPermissionPolicy(admin, DevicePolicyManager.PERMISSION_POLICY_PROMPT);
        } catch (RuntimeException ignored) {
        }
        try {
            d.clearDeviceOwnerApp(c.getPackageName());
            return true;
        } catch (RuntimeException e) {
            return false;
        }
    }
}
