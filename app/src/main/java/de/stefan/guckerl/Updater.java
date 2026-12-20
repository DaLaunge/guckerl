// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.os.Build;

import org.json.JSONObject;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.security.MessageDigest;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Self update. A kiosk phone (device owner) installs by itself; any other phone only when the PC helper asks for it, and
 * Android then lets the user confirm. Fetches {@code version.json} from the update service of the PC helper,
 * and when the versionCode is higher, downloads the APK, checks its SHA-256 and installs it without any prompt.
 * The automatic check does nothing on a phone that is not device owner or that has no update address.
 */
final class Updater {
    static final String ACTION_RESULT = "de.stefan.guckerl.INSTALL_RESULT";
    /** Time of the last update the PC helper asked for; UpdateReceiver reopens the app after such an update. */
    static final String PREF_REOPEN = "reopenAfterUpdate";
    private static final AtomicBoolean running = new AtomicBoolean();

    /** What the last run did: false = there was nothing newer. */
    private static volatile boolean found;

    private Updater() {
    }

    /** Normalizes what the user typed: adds http:// and the default port 9001, removes a trailing slash. */
    static String normalize(String s) {
        if (s == null) return "";
        s = s.trim();
        if (s.isEmpty()) return "";
        if (!s.contains("://")) s = "http://" + s;
        String rest = s.substring(s.indexOf("://") + 3);
        if (!rest.contains(":") && !rest.contains("/")) s = s + ":9001";
        while (s.endsWith("/")) s = s.substring(0, s.length() - 1);
        return s;
    }

    /**
     * Runs on a worker thread. The callback gets true when the update service answered (whether or not there was
     * something to install), false when it was not reachable or the update failed; the caller tries again later then.
     */
    static void check(Context ctx, String baseUrl, java.util.function.Consumer<Boolean> done) {
        if (baseUrl == null || baseUrl.isEmpty() || !Kiosk.isOwner(ctx) || !running.compareAndSet(false, true)) {
            if (done != null) done.accept(true);
            return;
        }
        final Context app = ctx.getApplicationContext();
        Thread t = new Thread(() -> {
            boolean ok = false;
            try {
                ok = run(app, baseUrl);
            } catch (Exception ignored) {
            } finally {
                running.set(false);
            }
            if (done != null) done.accept(ok);
        }, "updater");
        t.setDaemon(true);
        t.start();
    }

    /**
     * The update the PC helper asked for, also on an ordinary phone. The callback gets a message for the user
     * (null: the installation has started, Android takes over).
     */
    static void request(Context ctx, String baseUrl, java.util.function.Consumer<String> done) {
        if (!running.compareAndSet(false, true)) {
            done.accept("Ein Update läuft schon");
            return;
        }
        final Context app = ctx.getApplicationContext();
        Thread t = new Thread(() -> {
            String message;
            try {
                found = false;
                if (!run(app, baseUrl)) message = "Update fehlgeschlagen (Datei fehlerhaft)";
                else message = found ? null : "Die App ist schon aktuell";
            } catch (Exception e) {
                message = "Update nicht möglich: PC nicht erreichbar";
            } finally {
                running.set(false);
            }
            done.accept(message);
        }, "updater");
        t.setDaemon(true);
        t.start();
    }

    @SuppressWarnings("deprecation")
    private static long installedCode(Context c) throws Exception {
        android.content.pm.PackageInfo pi = c.getPackageManager().getPackageInfo(c.getPackageName(), 0);
        return Build.VERSION.SDK_INT >= 28 ? pi.getLongVersionCode() : pi.versionCode;
    }

    private static boolean run(Context c, String base) throws Exception {
        String json = new String(readAll(open(base + "/version.json"), 8192), "UTF-8");
        JSONObject o = new JSONObject(json);
        long code = o.getLong("versionCode");
        String file = o.getString("file");
        String sha = o.getString("sha256");
        if (code <= installedCode(c)) return true;
        if (file.contains("/") || file.contains("\\") || !file.endsWith(".apk")) return false;

        File apk = new File(c.getCacheDir(), "update.apk");
        MessageDigest md = MessageDigest.getInstance("SHA-256");
        try (InputStream in = open(base + "/" + file); OutputStream out = new FileOutputStream(apk)) {
            byte[] buf = new byte[65536];
            int n;
            while ((n = in.read(buf)) > 0) {
                md.update(buf, 0, n);
                out.write(buf, 0, n);
            }
        }
        StringBuilder hex = new StringBuilder();
        for (byte b : md.digest()) hex.append(String.format("%02x", b));
        if (!hex.toString().equalsIgnoreCase(sha)) {
            apk.delete();
            return false;
        }
        found = true;
        install(c, apk);
        return true;
    }

    private static InputStream open(String url) throws Exception {
        HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
        h.setConnectTimeout(8000);
        h.setReadTimeout(30000);
        if (h.getResponseCode() != 200) throw new java.io.IOException("HTTP " + h.getResponseCode());
        return h.getInputStream();
    }

    private static byte[] readAll(InputStream in, int max) throws Exception {
        try (InputStream i = in) {
            java.io.ByteArrayOutputStream bo = new java.io.ByteArrayOutputStream();
            byte[] buf = new byte[1024];
            int n;
            while ((n = i.read(buf)) > 0 && bo.size() < max) bo.write(buf, 0, n);
            return bo.toByteArray();
        }
    }

    /** Installs the APK through a PackageInstaller session; as device owner this needs no confirmation. */
    private static void install(Context c, File apk) throws Exception {
        PackageInstaller pi = c.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams sp = new PackageInstaller.SessionParams(
                PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        sp.setAppPackageName(c.getPackageName());
        if (Build.VERSION.SDK_INT >= 31) sp.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED);
        int id = pi.createSession(sp);
        PackageInstaller.Session s = pi.openSession(id);
        try {
            try (InputStream in = new FileInputStream(apk); OutputStream out = s.openWrite("guckerl.apk", 0, apk.length())) {
                byte[] buf = new byte[65536];
                int n;
                while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
                s.fsync(out);
            }
            Intent i = new Intent(c, UpdateReceiver.class).setAction(ACTION_RESULT);
            int flags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0);
            s.commit(PendingIntent.getBroadcast(c, id, i, flags).getIntentSender());
        } catch (Exception e) {
            s.abandon();
            throw e;
        } finally {
            s.close();
        }
    }
}
