// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

/** Chooses the camera's target frame rate range. */
public final class FpsPicker {
    /** Below this rate the camera may slow down in dim light (so 60 fps becomes 30 fps instead of a dark picture). */
    private static final int DIM_LIGHT_FLOOR = 30;

    /** The frame rates that can be chosen. The camera runs at 30 or 60; below 30 the app leaves pictures out. */
    public static final int[] RATES = {10, 15, 20, 30, 60};

    /** The offered rate that is closest to the wanted one. */
    public static int snap(int wanted) {
        int best = RATES[0];
        for (int r : RATES) if (Math.abs(r - wanted) < Math.abs(best - wanted)) best = r;
        return best;
    }

    /**
     * Thins out the camera's pictures to a lower rate: pass the time of each picture and keep the returned value.
     *
     * @return the time the next picture is due, or -1 if this one is to be left out
     */
    public static long nextDue(long due, long timeNs, int rate) {
        if (timeNs + 8_000_000L < due) return -1;      // a little early still counts, camera times are not exact
        long step = 1_000_000_000L / rate;
        return Math.max(due + step, timeNs + step / 2);
    }

    private FpsPicker() {
    }

    /**
     * @param ranges the ranges the camera offers, as {lower, upper} pairs
     * @param cap    the highest frame rate wanted
     * @return the range to use, or null if the camera offers nothing up to {@code cap}
     */
    public static int[] pick(int[][] ranges, int cap) {
        int maxHi = -1;
        for (int[] r : ranges) {
            if (r[1] <= cap && r[1] > maxHi) maxHi = r[1];
        }
        if (maxHi < 0) return null;
        int[] best = null;
        for (int[] r : ranges) {
            if (r[1] != maxHi) continue;
            if (best == null) {
                best = r;
            } else if (maxHi > DIM_LIGHT_FLOOR) {
                // prefer the largest lower bound that still lets the camera drop to 30 fps in dim light
                boolean rOk = r[0] <= DIM_LIGHT_FLOOR, bestOk = best[0] <= DIM_LIGHT_FLOOR;
                if (rOk && !bestOk) best = r;
                else if (rOk && bestOk && r[0] > best[0]) best = r;
                else if (!rOk && !bestOk && r[0] < best[0]) best = r;
            } else if (r[0] > best[0]) {
                best = r;    // up to 30 fps: the steadiest range (highest lower bound)
            }
        }
        return best;
    }

    /** The highest frame rate a stream size can deliver, from its shortest frame duration in ns (0 = unknown). */
    public static int maxFps(long minFrameDurationNs) {
        return minFrameDurationNs <= 0 ? 0 : (int) (1_000_000_000L / minFrameDurationNs);
    }
}
