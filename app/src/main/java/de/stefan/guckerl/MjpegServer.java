// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.os.SystemClock;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.BlockingQueue;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;

/** Minimal HTTP server: /video (MJPEG stream), /snapshot (single JPEG), / (viewer page). */
public class MjpegServer {
    /**
     * The sound of the viewer page. An audio element that loads a live stream by itself collects a fixed amount before it
     * starts and never catches up: with AAC (8 KB per second) that is many seconds. So the page feeds the element itself
     * (Media Source, which works without https) and jumps forward whenever it falls more than 0.6 s behind.
     */
    private static final String PAGE_SOUND =
            "var a=document.getElementById('a');"
            + "function plain(){a.src='/audio';}"
            + "if(!window.MediaSource||!MediaSource.isTypeSupported('audio/aac'))plain();else{"
            + "var ms=new MediaSource(),q=[],sb;a.src=URL.createObjectURL(ms);"
            + "function feed(){if(sb.updating)return;var b=sb.buffered,n=b.length;"
            + "if(n){var end=b.end(n-1);"
            + "if(end-a.currentTime>0.6||a.currentTime<b.start(n-1))a.currentTime=Math.max(b.start(n-1),end-0.25);"
            + "if(a.currentTime-b.start(0)>20){sb.remove(0,a.currentTime-5);return;}"
            + "if(a.paused)a.play().catch(function(){});}"
            + "if(q.length)sb.appendBuffer(q.shift());}"
            + "ms.addEventListener('sourceopen',function(){sb=ms.addSourceBuffer('audio/aac');"
            + "sb.addEventListener('updateend',feed);"
            + "fetch('/audio',{cache:'no-store'}).then(function(r){"
            + "if((r.headers.get('content-type')||'').indexOf('aac')<0){plain();return;}"
            + "var rd=r.body.getReader();(function pump(){rd.read().then(function(x){"
            + "if(x.done)return;q.push(x.value);feed();pump();});})();});},{once:true});}";

    private static final String PAGE =
            "<!doctype html><html><head><meta charset=utf-8><title>Guckerl</title></head>"
            + "<body style='margin:0;background:#000'>"
            + "<img src='/video' style='width:100vw;height:100vh;object-fit:contain'>"
            + "<audio id=a autoplay></audio><script>" + PAGE_SOUND + "</script></body></html>";

    public static final int AUDIO_RATE = 48000;

    private volatile String infoName = "Guckerl";
    private volatile String battery = "";

    /** Charge of the phone in percent, with a "+" while charging; reported by /info. */
    public void setBattery(String b) {
        battery = b == null ? "" : b;
    }
    private volatile String appVersion = "";

    /** The app's version, reported by /info so that the PC helper can tell whether both parts fit together. */
    public void setVersion(String version) {
        appVersion = version == null ? "" : version.trim();
    }

    /** The camera name that /info reports; the PC helper uses it to find the phone over any connection. */
    public void setInfoName(String name) {
        infoName = name == null || name.trim().isEmpty() ? "Guckerl" : name.trim();
    }

    private final List<BlockingQueue<byte[]>> audioClients = new CopyOnWriteArrayList<>();
    /** Listeners of /audio?ts=1: every piece carries its capture time, so the PC helper can play phones in sync. */
    private final List<BlockingQueue<byte[]>> timedClients = new CopyOnWriteArrayList<>();
    private final List<BlockingQueue<byte[]>> aacClients = new CopyOnWriteArrayList<>();
    /** What the PC helper may ask for and change on the phone (implemented by the activity). */
    public interface Control {
        boolean enabled();

        /** Text lines "key=value" describing the current settings. */
        String state();

        /** Applies the given settings and returns the new state. */
        String apply(Map<String, String> query);
    }

    private volatile Control control;

    public void setControl(Control c) {
        control = c;
    }

    private volatile boolean aacFailed;         // the phone has no usable AAC encoder: stay with WAV
    private AacEncoder aacEncoder;              // only touched by the audio thread (publishAudio)
    private final int port;
    private final Object lock = new Object();
    private final AtomicInteger clients = new AtomicInteger();
    private byte[] frame;
    private long frameTime;                     // capture time of the frame on the phone's clock (0 = none)
    private long seq;
    private volatile boolean running;
    private volatile boolean paused;
    private ServerSocket serverSocket;

    public MjpegServer(int port) {
        this.port = port;
    }

    public void start() throws IOException {
        serverSocket = new ServerSocket(port);
        running = true;
        Thread t = new Thread(() -> {
            while (running) {
                try {
                    Socket s = serverSocket.accept();
                    Thread c = new Thread(() -> handle(s));
                    c.setDaemon(true);
                    c.start();
                } catch (IOException e) {
                    break;
                }
            }
        }, "mjpeg-accept");
        t.setDaemon(true);
        t.start();
    }

    public void stop() {
        running = false;
        try {
            if (serverSocket != null) serverSocket.close();
        } catch (IOException ignored) {
        }
        synchronized (lock) {
            lock.notifyAll();
        }
    }

    public void setPaused(boolean p) {
        paused = p;
    }

    public boolean isPaused() {
        return paused;
    }

    public int clientCount() {
        return clients.get();
    }

    /** The clock of all capture times: microseconds since the phone booted. The helper reads it from /time. */
    static long nowUs() {
        return SystemClock.elapsedRealtimeNanos() / 1000;
    }

    /** Sound goes out as AAC (about 64 kbit/s); only a phone without a usable encoder sends uncompressed WAV. */
    public void publishAudio(byte[] pcm, long timeUs) {
        offerAll(audioClients, pcm);                                        // only filled after the encoder failed
        boolean wanted = !aacClients.isEmpty() || !timedClients.isEmpty();
        if (wanted && !aacFailed) {
            try {
                if (aacEncoder == null) aacEncoder = new AacEncoder(AUDIO_RATE, 64000);
                for (AacEncoder.Frame f : aacEncoder.encode(pcm, timeUs)) {
                    offerAll(aacClients, f.data);
                    offerTimed(f.data, f.timeUs);
                }
            } catch (Exception e) {
                aacFailed = true;                // listeners get WAV from now on (they reconnect)
                releaseEncoder();
            }
        } else if (aacFailed) {
            offerTimed(pcm, timeUs);
        } else {
            releaseEncoder();
        }
    }

    /** 8 bytes capture time, 4 bytes length, then the sound. */
    private void offerTimed(byte[] data, long timeUs) {
        if (timedClients.isEmpty()) return;
        offerAll(timedClients, ByteBuffer.allocate(12 + data.length).putLong(timeUs).putInt(data.length).put(data).array());
    }

    private void releaseEncoder() {
        if (aacEncoder != null) {
            aacEncoder.release();
            aacEncoder = null;
        }
    }

    private static void offerAll(List<BlockingQueue<byte[]>> clients, byte[] data) {
        for (BlockingQueue<byte[]> q : clients) {
            if (!q.offer(data)) {
                q.poll();
                q.offer(data);
            }
        }
    }

    public void publish(byte[] jpeg) {
        publish(jpeg, 0);
    }

    public void publish(byte[] jpeg, long timeUs) {
        synchronized (lock) {
            frame = jpeg;
            frameTime = timeUs;
            seq++;
            lock.notifyAll();
        }
    }

    private void handle(Socket s) {
        clients.incrementAndGet();
        try (Socket socket = s) {
            socket.setTcpNoDelay(true);
            // a small send buffer keeps the delay low and makes a slow viewer noticeable at once
            try {
                socket.setSendBufferSize(96 * 1024);
            } catch (Exception ignored) {
            }
            BufferedReader in = new BufferedReader(
                    new InputStreamReader(socket.getInputStream(), StandardCharsets.US_ASCII));
            socket.setSoTimeout(5000);
            String line = in.readLine();
            if (line == null) return;
            String[] parts = line.split(" ");
            String method = parts.length > 0 ? parts[0] : "GET";
            String path = parts.length > 1 ? parts[1] : "/";
            // the header lines: only the one that proves the request comes from the helper matters
            boolean controlHeader = false;
            String header;
            while ((header = in.readLine()) != null && !header.isEmpty()) {
                if (header.regionMatches(true, 0, "X-Guckerl-Control:", 0, 18)) controlHeader = true;
            }
            socket.setSoTimeout(0);
            OutputStream out = socket.getOutputStream();
            if (path.startsWith("/time")) {
                respond(out, "200 OK", "text/plain", Long.toString(nowUs()).getBytes(StandardCharsets.US_ASCII));
            } else if (path.startsWith("/info")) {
                respond(out, "200 OK", "text/plain; charset=utf-8",
                        ("GUCKERL1|" + infoName + "|" + port + "|" + appVersion + "|" + battery).getBytes(StandardCharsets.UTF_8));
            } else if (path.startsWith("/control/")) {
                handleControl(out, method, path, controlHeader, socket.getInetAddress().getHostAddress());
            } else if (path.startsWith("/audio")) {
                if ("1".equals(parseQuery(path).get("ts"))) streamTimedAudio(out);
                else streamAudio(out);
            } else if (path.startsWith("/video")) {
                stream(out, fpsLimit(path));
            } else if (path.startsWith("/snapshot")) {
                byte[] f;
                synchronized (lock) {
                    f = frame;
                }
                if (f == null) {
                    respond(out, "503 Service Unavailable", "text/plain", "no frame yet".getBytes());
                } else {
                    respond(out, "200 OK", "image/jpeg", f);
                }
            } else {
                respond(out, "200 OK", "text/html; charset=utf-8", PAGE.getBytes(StandardCharsets.UTF_8));
            }
        } catch (IOException ignored) {
        } finally {
            clients.decrementAndGet();
        }
    }

    private void streamAudio(OutputStream out) throws IOException {
        if (!aacFailed) {
            streamAac(out);
            return;
        }
        out.write(("HTTP/1.1 200 OK\r\nContent-Type: audio/wav\r\nCache-Control: no-cache\r\n"
                + "Connection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        // WAV header with unknown (maximum) length for endless streaming.
        byte[] h = new byte[44];
        put(h, 0, "RIFF");
        le32(h, 4, 0xFFFFFFFF);
        put(h, 8, "WAVEfmt ");
        le32(h, 16, 16);
        h[20] = 1;
        h[22] = 1;
        le32(h, 24, AUDIO_RATE);
        le32(h, 28, AUDIO_RATE * 2);
        h[32] = 2;
        h[34] = 16;
        put(h, 36, "data");
        le32(h, 40, 0xFFFFFFFF);
        out.write(h);
        BlockingQueue<byte[]> q = new LinkedBlockingQueue<>(100);
        audioClients.add(q);
        try {
            while (running) {
                byte[] chunk;
                try {
                    chunk = q.poll(2, TimeUnit.SECONDS);
                } catch (InterruptedException e) {
                    return;
                }
                if (chunk == null) continue;
                out.write(chunk);
                out.flush();
            }
        } finally {
            audioClients.remove(q);
        }
    }

    /** The same sound with capture times, for the PC helper. */
    private void streamTimedAudio(OutputStream out) throws IOException {
        boolean wav = aacFailed;
        out.write(("HTTP/1.1 200 OK\r\nContent-Type: application/x-guckerl-audio; codec=" + (wav ? "wav" : "aac")
                + "\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        out.flush();
        BlockingQueue<byte[]> q = new LinkedBlockingQueue<>(100);
        timedClients.add(q);
        try {
            while (running && aacFailed == wav) {
                byte[] chunk;
                try {
                    chunk = q.poll(2, TimeUnit.SECONDS);
                } catch (InterruptedException e) {
                    return;
                }
                if (chunk == null) continue;
                out.write(chunk);
                out.flush();
            }
        } finally {
            timedClients.remove(q);
        }
    }

    private void streamAac(OutputStream out) throws IOException {
        out.write(("HTTP/1.1 200 OK\r\nContent-Type: audio/aac\r\nCache-Control: no-cache\r\n"
                + "Connection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        BlockingQueue<byte[]> q = new LinkedBlockingQueue<>(200);
        aacClients.add(q);
        try {
            while (running && !aacFailed) {
                byte[] chunk;
                try {
                    chunk = q.poll(2, TimeUnit.SECONDS);
                } catch (InterruptedException e) {
                    return;
                }
                if (chunk == null) continue;
                out.write(chunk);
                out.flush();
            }
        } finally {
            aacClients.remove(q);
        }
    }

    private static void put(byte[] b, int off, String s) {
        for (int i = 0; i < s.length(); i++) b[off + i] = (byte) s.charAt(i);
    }

    private static void le32(byte[] b, int off, int v) {
        b[off] = (byte) v;
        b[off + 1] = (byte) (v >> 8);
        b[off + 2] = (byte) (v >> 16);
        b[off + 3] = (byte) (v >> 24);
    }

    /**
     * Remote control. A browser page on another site cannot send the custom header, so a web page cannot switch the
     * camera behind the user's back; the PC helper sends it with every request.
     */
    private void handleControl(OutputStream out, String method, String path, boolean controlHeader, String from) throws IOException {
        if (!controlHeader) {
            respond(out, "403 Forbidden", "text/plain", "header missing".getBytes(StandardCharsets.US_ASCII));
            return;
        }
        Control c = control;
        boolean enabled = c != null && c.enabled();
        if (path.startsWith("/control/state")) {
            String body = enabled ? c.state() : "enabled=0\n";
            respond(out, "200 OK", "text/plain; charset=utf-8", body.getBytes(StandardCharsets.UTF_8));
        } else if (path.startsWith("/control/set")) {
            if (!"POST".equals(method)) {
                respond(out, "405 Method Not Allowed", "text/plain", "POST needed".getBytes(StandardCharsets.US_ASCII));
            } else if (!enabled) {
                respond(out, "403 Forbidden", "text/plain", "remote control is off".getBytes(StandardCharsets.US_ASCII));
            } else {
                Map<String, String> q = parseQuery(path);
                q.put("_from", from);               // the address of the caller, set here so a request cannot fake it
                respond(out, "200 OK", "text/plain; charset=utf-8", c.apply(q).getBytes(StandardCharsets.UTF_8));
            }
        } else {
            respond(out, "404 Not Found", "text/plain", "unknown".getBytes(StandardCharsets.US_ASCII));
        }
    }

    static Map<String, String> parseQuery(String path) {
        Map<String, String> q = new HashMap<>();
        int i = path.indexOf('?');
        if (i < 0) return q;
        for (String pair : path.substring(i + 1).split("&")) {
            int e = pair.indexOf('=');
            if (e <= 0) continue;
            try {
                q.put(java.net.URLDecoder.decode(pair.substring(0, e), "UTF-8"),
                        java.net.URLDecoder.decode(pair.substring(e + 1), "UTF-8"));
            } catch (java.io.UnsupportedEncodingException ignored) {
            }
        }
        return q;
    }

    private void respond(OutputStream out, String status, String type, byte[] body) throws IOException {
        out.write(("HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: "
                + body.length + "\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n")
                .getBytes(StandardCharsets.US_ASCII));
        out.write(body);
        out.flush();
    }

    /** Optional "fps=N" query parameter: limits the frame rate of one viewer (for previews), 0 = unlimited. */
    private static int fpsLimit(String path) {
        int i = path.indexOf("fps=");
        if (i < 0) return 0;
        int j = i + 4, n = 0;
        while (j < path.length() && Character.isDigit(path.charAt(j)) && n < 1000) {
            n = n * 10 + (path.charAt(j) - '0');
            j++;
        }
        return n;
    }

    private final Object statLock = new Object();
    private float minRatio = -1f;

    private void reportRatio(float ratio) {
        synchronized (statLock) {
            if (minRatio < 0f || ratio < minRatio) minRatio = ratio;
        }
    }

    /**
     * Lowest share of the produced frames that a full-rate viewer received since the last call (0..1),
     * or -1 if no full-rate viewer reported anything. Preview viewers with a frame rate limit are not counted.
     */
    public float takeMinRatio() {
        synchronized (statLock) {
            float r = minRatio;
            minRatio = -1f;
            return r;
        }
    }

    private void stream(OutputStream out, int fps) throws IOException {
        out.write(("HTTP/1.1 200 OK\r\nContent-Type: multipart/x-mixed-replace; boundary=frame\r\n"
                + "Cache-Control: no-cache\r\nConnection: close\r\n\r\n")
                .getBytes(StandardCharsets.US_ASCII));
        long last = -1;
        long minGap = fps > 0 ? 1000L / fps : 0;
        long nextDue = 0;
        int delivered = 0, skipped = 0;
        long windowStart = System.currentTimeMillis();
        while (running) {
            byte[] f;
            long time;
            long prevSeq;
            synchronized (lock) {
                prevSeq = last;
                while (running && seq == last) {
                    try {
                        lock.wait(2000);
                    } catch (InterruptedException e) {
                        return;
                    }
                    if (seq == last) break;
                }
                f = frame;
                time = frameTime;
                last = seq;
            }
            if (f == null) continue;
            if (minGap > 0) {
                // running schedule: sends close to the requested rate, skips frames that come too early
                long now = System.currentTimeMillis();
                if (now < nextDue) continue;
                nextDue = Math.max(nextDue, now - minGap) + minGap;
            } else if (prevSeq >= 0 && last != prevSeq) {
                // full-rate viewer: count frames that were produced while this viewer was still busy
                skipped += (int) Math.max(0, last - prevSeq - 1);
                delivered++;
            }
            out.write(("--frame\r\nContent-Type: image/jpeg\r\nContent-Length: " + f.length
                    + (time > 0 ? "\r\nX-Guckerl-Time: " + time : "") + "\r\n\r\n")
                    .getBytes(StandardCharsets.US_ASCII));
            out.write(f);
            out.write("\r\n".getBytes(StandardCharsets.US_ASCII));
            out.flush();
            long now = System.currentTimeMillis();
            if (minGap == 0 && now - windowStart >= 1000) {
                if (delivered + skipped >= 5) reportRatio(delivered / (float) (delivered + skipped));
                delivered = 0;
                skipped = 0;
                windowStart = now;
            }
        }
    }
}
