// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

/**
 * Chooses the JPEG quality. In automatic mode it follows how well the viewers keep up: when frames have to be skipped
 * because the connection is too slow, the quality (and with it the frame size) is lowered; when the viewers keep up for
 * two seconds in a row, the quality rises again in steps.
 */
public final class QualityController {
    public static final int MIN = 25;
    public static final int MAX = 90;
    private static final int START = 70;

    private volatile int mode;            // 0 = automatic, otherwise a fixed JPEG quality
    private volatile int quality = START;
    private int good;                     // seconds in a row without trouble (negative = waiting after a reduction)

    public synchronized void setMode(int newMode) {
        mode = newMode;
        good = 0;
        quality = newMode > 0 ? clamp(newMode) : START;
    }

    public boolean isAuto() {
        return mode == 0;
    }

    public int mode() {
        return mode;
    }

    public int quality() {
        return quality;
    }

    /**
     * Call once per second.
     *
     * @param ratio share of the produced frames that the slowest full-rate viewer received (0..1), or a negative value
     *              if no such viewer is connected
     */
    public synchronized void update(float ratio) {
        if (mode > 0 || ratio < 0f) return;
        int q = quality;
        if (ratio < 0.85f) {
            q -= ratio < 0.5f ? 15 : 8;
            good = -2;
        } else if (ratio >= 0.97f) {
            good++;
            if (good >= 2) {
                q += 5;
                good = 0;
            }
        } else if (good > 0) {
            good = 0;
        }
        quality = clamp(q);
    }

    private static int clamp(int q) {
        return Math.max(MIN, Math.min(MAX, q));
    }
}
