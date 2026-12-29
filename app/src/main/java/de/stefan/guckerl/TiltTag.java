// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import java.nio.charset.StandardCharsets;
import java.util.Locale;

/**
 * Puts the phone's tilt into a JPEG as an invisible comment ("guckerl:r=-0.30;p=38.2;"): r = how far the picture is
 * rotated against the horizon in degrees, p = how many degrees the camera looks down, l = only while the app's lock is
 * on: the quarter turns (clockwise) the PC helper has to keep. The picture itself is not changed,
 * so OBS and every other viewer show it as before; only the PC helper reads the numbers to draw its level line.
 */
final class TiltTag {
    private TiltTag() {
    }

    static byte[] embed(byte[] jpg, float roll, float pitch, int lock) {
        if (jpg == null || jpg.length < 8 || (jpg[0] & 0xFF) != 0xFF || (jpg[1] & 0xFF) != 0xD8) return jpg;
        StringBuilder sb = new StringBuilder("guckerl:");
        if (!Float.isNaN(roll)) sb.append(String.format(Locale.US, "r=%.2f;", roll));
        if (!Float.isNaN(pitch)) sb.append(String.format(Locale.US, "p=%.1f;", pitch));
        if (lock >= 0) sb.append("l=").append(lock).append(';');
        if (sb.length() == 8) return jpg;
        byte[] text = sb.toString().getBytes(StandardCharsets.US_ASCII);
        int at = 2;                                   // right after the start marker ...
        if ((jpg[2] & 0xFF) == 0xFF && (jpg[3] & 0xFF) == 0xE0) {
            at = 4 + (((jpg[4] & 0xFF) << 8) | (jpg[5] & 0xFF));   // ... or after the JFIF header
            if (at > jpg.length) return jpg;
        }
        int segment = text.length + 2;
        byte[] out = new byte[jpg.length + 4 + text.length];
        System.arraycopy(jpg, 0, out, 0, at);
        out[at] = (byte) 0xFF;
        out[at + 1] = (byte) 0xFE;
        out[at + 2] = (byte) (segment >> 8);
        out[at + 3] = (byte) segment;
        System.arraycopy(text, 0, out, at + 4, text.length);
        System.arraycopy(jpg, at, out, at + 4 + text.length, jpg.length - at);
        return out;
    }
}
