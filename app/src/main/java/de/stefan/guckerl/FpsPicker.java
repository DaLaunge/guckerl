// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

/** Chooses the camera's target frame rate range. */
public final class FpsPicker {
    /** Below this rate the camera may slow down in dim light (so 60 fps becomes 30 fps instead of a dark picture). */
    private static final int DIM_LIGHT_FLOOR = 30;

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
