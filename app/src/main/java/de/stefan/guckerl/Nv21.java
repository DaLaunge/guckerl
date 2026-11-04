// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import java.nio.ByteBuffer;

/** Converts the planes of a YUV_420_888 camera image to the NV21 layout (Y plane, then interleaved V/U). */
public final class Nv21 {
    private Nv21() {
    }

    /** Work arrays that one encoder thread reuses, so that no big arrays are allocated for every frame. */
    public static final class Scratch {
        byte[] u = new byte[0];
        byte[] v = new byte[0];
        byte[] out = new byte[0];
    }

    /**
     * The chroma planes are copied in one block each and then read from plain arrays; reading them sample by sample
     * from the buffers is several times slower. Any row and pixel stride is supported.
     *
     * @return the NV21 data (owned by {@code s}, valid until the next call with the same scratch)
     */
    public static byte[] convert(int w, int h,
                                 ByteBuffer yb, int yRowStride,
                                 ByteBuffer ub, int uRowStride, int uPixelStride,
                                 ByteBuffer vb, int vRowStride, int vPixelStride,
                                 Scratch s) {
        int size = w * h * 3 / 2;
        if (s.out.length != size) s.out = new byte[size];
        byte[] out = s.out;

        ByteBuffer y = yb.duplicate();
        if (yRowStride == w) {
            y.position(0);
            y.get(out, 0, w * h);
        } else {
            for (int row = 0; row < h; row++) {
                y.position(row * yRowStride);
                y.get(out, row * w, w);
            }
        }

        ByteBuffer ud = ub.duplicate();
        ud.position(0);
        int un = ud.remaining();
        if (s.u.length < un) s.u = new byte[un];
        ud.get(s.u, 0, un);

        ByteBuffer vd = vb.duplicate();
        vd.position(0);
        int vn = vd.remaining();
        if (s.v.length < vn) s.v = new byte[vn];
        vd.get(s.v, 0, vn);

        byte[] u = s.u, v = s.v;
        int o = w * h;
        int cw = w / 2, ch = h / 2;
        for (int r = 0; r < ch; r++) {
            int ru = r * uRowStride, rv = r * vRowStride;
            for (int c = 0; c < cw; c++) {
                out[o++] = v[rv + c * vPixelStride];
                out[o++] = u[ru + c * uPixelStride];
            }
        }
        return out;
    }
}
