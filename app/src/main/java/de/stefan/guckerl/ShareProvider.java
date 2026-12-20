// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;

import java.io.File;
import java.io.FileNotFoundException;

/**
 * Hands files copied to the cache folder to mail, messenger and nearby-share apps:
 * the PC helper zip and the app's own APK (to install or update Guckerl on another phone).
 */
public class ShareProvider extends ContentProvider {
    public static final String AUTHORITY = "de.stefan.guckerl.share";
    public static final String FILE_NAME = "GuckerlHelper.zip";
    public static final String APK_NAME = "Guckerl.apk";
    public static final String APK_TYPE = "application/vnd.android.package-archive";

    private static String name(Uri uri) {
        return APK_NAME.equals(uri.getLastPathSegment()) ? APK_NAME : FILE_NAME;
    }

    private File file(Uri uri) {
        return new File(new File(getContext().getCacheDir(), "share"), name(uri));
    }

    @Override
    public boolean onCreate() {
        return true;
    }

    @Override
    public Cursor query(Uri uri, String[] projection, String selection, String[] args, String sort) {
        MatrixCursor c = new MatrixCursor(new String[]{OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE});
        c.addRow(new Object[]{name(uri), file(uri).length()});
        return c;
    }

    @Override
    public String getType(Uri uri) {
        return APK_NAME.equals(name(uri)) ? APK_TYPE : "application/zip";
    }

    @Override
    public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
        return ParcelFileDescriptor.open(file(uri), ParcelFileDescriptor.MODE_READ_ONLY);
    }

    @Override
    public Uri insert(Uri uri, ContentValues values) {
        throw new UnsupportedOperationException();
    }

    @Override
    public int delete(Uri uri, String selection, String[] args) {
        return 0;
    }

    @Override
    public int update(Uri uri, ContentValues values, String selection, String[] args) {
        return 0;
    }
}
