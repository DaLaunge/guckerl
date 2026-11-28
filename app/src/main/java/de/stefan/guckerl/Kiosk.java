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

    /** Sets up the policies (idempotent, cheap) and pins the activity. Every step may fail on its own. */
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
            d.setStatusBarDisabled(admin, PIN);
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
        lock(a);
    }

    /**
     * Pinning is switched off for now (1.23.1): on a Galaxy S21 5G the buttons did not react in lock task mode, so the
     * kiosk could not be left. While this is false the app only is the home app; system windows can appear.
     */
    private static final boolean PIN = false;

    static void lock(Activity a) {
        try {
            ActivityManager am = (ActivityManager) a.getSystemService(Context.ACTIVITY_SERVICE);
            boolean locked = am.getLockTaskModeState() != ActivityManager.LOCK_TASK_MODE_NONE;
            if (PIN && !locked) a.startLockTask();
            else if (!PIN && locked) a.stopLockTask();
        } catch (RuntimeException ignored) {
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

    /** Removes device owner status and all policies that were set; the phone is an ordinary phone again. */
    static boolean release(Activity a) {
        if (!isOwner(a)) return false;
        DevicePolicyManager d = dpm(a);
        ComponentName admin = admin(a);
        try {
            a.stopLockTask();
        } catch (RuntimeException ignored) {
        }
        try {
            d.clearPackagePersistentPreferredActivities(admin, a.getPackageName());
            a.getPackageManager().setComponentEnabledSetting(new ComponentName(a, "de.stefan.guckerl.KioskHome"),
                    PackageManager.COMPONENT_ENABLED_STATE_DISABLED, PackageManager.DONT_KILL_APP);
            d.setKeyguardDisabled(admin, false);
            d.setStatusBarDisabled(admin, false);
            d.setLockTaskPackages(admin, new String[0]);
            d.setPermissionPolicy(admin, DevicePolicyManager.PERMISSION_POLICY_PROMPT);
        } catch (RuntimeException ignored) {
        }
        try {
            d.clearDeviceOwnerApp(a.getPackageName());
            return true;
        } catch (RuntimeException e) {
            return false;
        }
    }
}
