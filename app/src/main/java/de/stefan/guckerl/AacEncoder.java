// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.media.MediaCodec;
import android.media.MediaCodecInfo;
import android.media.MediaFormat;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.ArrayList;
import java.util.List;

/**
 * Compresses the microphone's PCM (mono, 16 bit) to AAC-LC and wraps every frame in an ADTS header, so that the
 * result can be played from an endless HTTP stream (audio/aac), starting at any frame.
 */
public class AacEncoder {
    private static final int[] RATES = {96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000};

    /** Samples of silence an AAC-LC encoder puts in front: what a player hears is this much older than the frame. */
    private static final int PRIMING = 2048;

    /** A finished AAC frame and the capture time of the sound a player gets out of it. */
    public static final class Frame {
        public final long timeUs;
        public final byte[] data;

        Frame(long timeUs, byte[] data) {
            this.timeUs = timeUs;
            this.data = data;
        }
    }

    private final MediaCodec codec;
    private long frames;
    private final int rateIndex;
    private final int rate;
    private long samples;
    private final MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();

    public AacEncoder(int sampleRate, int bitRate) throws IOException {
        rate = sampleRate;
        int idx = -1;
        for (int i = 0; i < RATES.length; i++) {
            if (RATES[i] == sampleRate) idx = i;
        }
        if (idx < 0) throw new IOException("unsupported sample rate " + sampleRate);
        rateIndex = idx;
        MediaFormat format = MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, sampleRate, 1);
        format.setInteger(MediaFormat.KEY_AAC_PROFILE, MediaCodecInfo.CodecProfileLevel.AACObjectLC);
        format.setInteger(MediaFormat.KEY_BIT_RATE, bitRate);
        format.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, 16384);
        codec = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_AUDIO_AAC);
        try {
            codec.configure(format, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE);
            codec.start();
        } catch (RuntimeException e) {
            codec.release();
            throw new IOException(e);
        }
    }

    /**
     * Feeds PCM recorded at timeUs and returns the finished AAC frames (each with ADTS header); may be empty at first.
     */
    public List<Frame> encode(byte[] pcm, long timeUs) {
        List<Frame> out = new ArrayList<>();
        long startUs = timeUs - samples * 1000000L / rate;      // when the first sample ever fed was recorded
        int offset = 0;
        while (offset < pcm.length) {
            int in = codec.dequeueInputBuffer(10000);
            if (in < 0) break;               // encoder is busy: drop this rest rather than block the microphone
            ByteBuffer buf = codec.getInputBuffer(in);
            buf.clear();
            int n = Math.min(buf.remaining(), pcm.length - offset);
            buf.put(pcm, offset, n);
            long pts = samples * 1000000L / rate;
            samples += n / 2;
            codec.queueInputBuffer(in, 0, n, pts, 0);
            offset += n;
        }
        while (true) {
            int idx = codec.dequeueOutputBuffer(info, 0);
            if (idx < 0) break;              // nothing ready yet, or only a format change message
            if ((info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) == 0 && info.size > 0) {
                ByteBuffer ob = codec.getOutputBuffer(idx);
                byte[] frame = new byte[info.size + 7];
                writeAdts(frame, info.size + 7);
                ob.position(info.offset);
                ob.get(frame, 7, info.size);
                out.add(new Frame(startUs + (frames++ * 1024 - PRIMING) * 1000000L / rate, frame));
            }
            codec.releaseOutputBuffer(idx, false);
        }
        return out;
    }

    /** 7-byte ADTS header: MPEG-4, AAC-LC, mono, no CRC. */
    void writeAdts(byte[] frame, int length) {
        writeAdtsHeader(frame, length, rateIndex);
    }

    static void writeAdtsHeader(byte[] frame, int length, int rateIndex) {
        int profile = 1;                      // AAC-LC (object type 2 minus 1)
        int channels = 1;
        frame[0] = (byte) 0xFF;
        frame[1] = (byte) 0xF1;
        frame[2] = (byte) ((profile << 6) | (rateIndex << 2) | (channels >> 2));
        frame[3] = (byte) (((channels & 3) << 6) | (length >> 11));
        frame[4] = (byte) ((length >> 3) & 0xFF);
        frame[5] = (byte) (((length & 7) << 5) | 0x1F);
        frame[6] = (byte) 0xFC;
    }

    public void release() {
        try {
            codec.stop();
        } catch (RuntimeException ignored) {
        }
        codec.release();
    }
}
