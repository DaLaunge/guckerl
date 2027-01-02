// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
// Guckerl Helper: finds Guckerl phones by name and gives OBS a fixed address per name.
// OBS opens http://localhost:9000/<name>/ and gets the picture through this program, which pulls it from the phone
// over the best connection (USB before WLAN) and switches by itself when a connection fails.
// Build: csc /target:winexe /win32icon:guckerl.ico /out:GuckerlHelper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll GuckerlHelper.cs Version.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Concurrent;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GuckerlHelper
{
    /// <summary>The tilt the phone writes into every picture as a JPEG comment ("guckerl:r=-0.30;p=38.2;") and the same
    /// comment put back into a picture the helper has changed.</summary>
    static class FrameTilt
    {
        public static bool Read(byte[] jpg, out float roll, out float pitch, out float x, out float y)
        {
            roll = float.NaN;
            pitch = float.NaN;
            x = float.NaN;
            y = float.NaN;
            bool has = false;
            int i = 2;
            while (i + 4 < jpg.Length && jpg[i] == 0xFF && i < 600)
            {
                int marker = jpg[i + 1];
                if (marker == 0xDA) break;
                int len = (jpg[i + 2] << 8) | jpg[i + 3];
                if (marker == 0xFE && len > 10 && i + 2 + len <= jpg.Length)
                {
                    string t = Encoding.ASCII.GetString(jpg, i + 4, len - 2);
                    if (t.StartsWith("guckerl:"))
                    {
                        has = true;
                        foreach (string part in t.Substring(8).Split(';'))
                        {
                            int eq = part.IndexOf('=');
                            if (eq < 1) continue;
                            float v;
                            if (!float.TryParse(part.Substring(eq + 1), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
                            if (part[0] == 'r') roll = v;
                            else if (part[0] == 'p') pitch = v;
                            else if (part[0] == 'x') x = v;
                            else if (part[0] == 'y') y = v;
                        }
                    }
                    break;
                }
                i += 2 + len;
            }
            return has;
        }

        /// <summary>Puts the comment right behind the start of the picture (a JPEG starts with FF D8).</summary>
        public static byte[] Embed(byte[] jpg, float roll, float pitch, float x, float y)
        {
            if (jpg.Length < 4) return jpg;
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            string t = "guckerl:" + (float.IsNaN(roll) ? "" : "r=" + roll.ToString("0.00", inv) + ";")
                + (float.IsNaN(pitch) ? "" : "p=" + pitch.ToString("0.0", inv) + ";")
                + (float.IsNaN(x) || float.IsNaN(y) ? "" : "x=" + x.ToString("0.00", inv) + ";y=" + y.ToString("0.00", inv) + ";");
            byte[] b = Encoding.ASCII.GetBytes(t);
            int len = b.Length + 2;
            byte[] o = new byte[jpg.Length + len + 2];
            o[0] = jpg[0];
            o[1] = jpg[1];
            o[2] = 0xFF;
            o[3] = 0xFE;
            o[4] = (byte)(len >> 8);
            o[5] = (byte)(len & 255);
            Buffer.BlockCopy(b, 0, o, 6, b.Length);
            Buffer.BlockCopy(jpg, 2, o, 6 + b.Length, jpg.Length - 2);
            return o;
        }
    }

    /// <summary>
    /// Straightens the barrel distortion ("fisheye") of a wide-angle phone camera, for the picture that goes to OBS.
    /// Every point of the corrected picture takes its colour from a point nearer to the centre of the phone's picture
    /// (radius r becomes r * (1 - k * r^2), r = 1 in the corners), so straight lines get straight and nothing black appears
    /// at the edges (the corners are cut off a little instead). The map is built once per picture size and strength;
    /// the pictures are cut up in rows and calculated on all processor cores.
    /// </summary>
    class LensFix
    {
        int mapW, mapH, mapS;
        int[] mapX, mapY;           // where every point of the new picture comes from, in 1/256 pixels
        static ImageCodecInfo jpegCodec;

        static ImageCodecInfo Jpeg()
        {
            if (jpegCodec == null)
            {
                foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    if (c.MimeType == "image/jpeg") { jpegCodec = c; break; }
            }
            return jpegCodec;
        }

        void BuildMap(int w, int h, int strength)
        {
            if (mapX != null && w == mapW && h == mapH && strength == mapS) return;
            double k = strength / 100.0 * 0.30;
            double cx = (w - 1) / 2.0, cy = (h - 1) / 2.0, rr = Math.Sqrt(cx * cx + cy * cy);
            int[] mx = new int[w * h], my = new int[w * h];
            int maxX = (w - 1) * 256, maxY = (h - 1) * 256;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    double nx = (x - cx) / rr, ny = (y - cy) / rr;
                    double f = 1 - k * (nx * nx + ny * ny);
                    int ix = (int)Math.Round((cx + (x - cx) * f) * 256);
                    int iy = (int)Math.Round((cy + (y - cy) * f) * 256);
                    mx[y * w + x] = ix < 0 ? 0 : (ix > maxX ? maxX : ix);
                    my[y * w + x] = iy < 0 ? 0 : (iy > maxY ? maxY : iy);
                }
            }
            mapX = mx;
            mapY = my;
            mapW = w;
            mapH = h;
            mapS = strength;
        }

        /// <summary>The corrected picture as JPEG; the original if anything goes wrong.</summary>
        public byte[] Apply(byte[] jpg, int strength)
        {
            try
            {
                float roll, pitch, tx, ty;
                bool hasTilt = FrameTilt.Read(jpg, out roll, out pitch, out tx, out ty);
                strength = Math.Max(-100, Math.Min(100, strength));
                if (strength == 0) return jpg;
                using (MemoryStream ms = new MemoryStream(jpg))
                using (Bitmap src = new Bitmap(ms))
                {
                    int w = src.Width, h = src.Height;
                    if (w < 16 || h < 16) return jpg;
                    BuildMap(w, h, strength);
                    int stride = w * 3;
                    byte[] a = new byte[stride * h];
                    BitmapData sd = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                    try
                    {
                        for (int y = 0; y < h; y++)
                            Marshal.Copy(new IntPtr(sd.Scan0.ToInt64() + (long)y * sd.Stride), a, y * stride, stride);
                    }
                    finally { src.UnlockBits(sd); }

                    int[] mx = mapX, my = mapY;
                    byte[] b = new byte[a.Length];
                    Parallel.For(0, h, delegate(int y)
                    {
                        int row = y * w, o = y * stride;
                        for (int x = 0; x < w; x++, o += 3)
                        {
                            int sx = mx[row + x], sy = my[row + x];
                            int x0 = sx >> 8, fx = sx & 255, y0 = sy >> 8, fy = sy & 255;
                            int x1 = x0 + 1 < w ? x0 + 1 : x0, y1 = y0 + 1 < h ? y0 + 1 : y0;
                            int p00 = y0 * stride + x0 * 3, p10 = y0 * stride + x1 * 3;
                            int p01 = y1 * stride + x0 * 3, p11 = y1 * stride + x1 * 3;
                            int w00 = (256 - fx) * (256 - fy), w10 = fx * (256 - fy), w01 = (256 - fx) * fy, w11 = fx * fy;
                            for (int c = 0; c < 3; c++)
                                b[o + c] = (byte)((a[p00 + c] * w00 + a[p10 + c] * w10 + a[p01 + c] * w01 + a[p11 + c] * w11 + 32768) >> 16);
                        }
                    });

                    using (Bitmap dst = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                    {
                        BitmapData dd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                        try
                        {
                            for (int y = 0; y < h; y++)
                                Marshal.Copy(b, y * stride, new IntPtr(dd.Scan0.ToInt64() + (long)y * dd.Stride), stride);
                        }
                        finally { dst.UnlockBits(dd); }
                        using (MemoryStream o = new MemoryStream(jpg.Length + 4096))
                        {
                            EncoderParameters ep = new EncoderParameters(1);
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                            dst.Save(o, Jpeg(), ep);
                            byte[] res = o.ToArray();
                            if (hasTilt) res = FrameTilt.Embed(res, roll, pitch, tx, ty);   // saving anew loses the comment
                            return res;
                        }
                    }
                }
            }
            catch (Exception)
            {
                return jpg;
            }
        }
    }

    /// <summary>One way to reach a phone (for example its USB or its WLAN address).</summary>
    class CamPath
    {
        public string Ip;
        public int Port = 8080;
        public DateTime Seen = DateTime.MinValue;
        public DateTime AliveSince = DateTime.MinValue;
        public DateTime FailedUntil = DateTime.MinValue;
        public string Kind = "";    // USB, LAN, WLAN or empty
        public int Rank = 3;        // lower is preferred

        public bool Alive { get { return (DateTime.Now - Seen).TotalSeconds < 8; } }
        public string Label { get { return (Kind.Length > 0 ? Kind + " " : "") + Ip; } }
    }

    class Cam
    {
        public string Name;
        public string Slug;
        public string Version = "";     // the version the phone's app reports
        public string Battery = "";     // percent, with "+" while charging; empty: the app does not tell
        public volatile int Lens;       // fisheye correction of the picture for OBS, 0 (off) to 100 (strongest)
        public readonly Dictionary<string, CamPath> Paths = new Dictionary<string, CamPath>();
        public Relay Relay;

        public string Ip
        {
            get
            {
                CamPath p = Hub.Pick(this, null);
                return p != null ? p.Ip : Hub.LastKnown(this) == null ? "" : Hub.LastKnown(this).Ip;
            }
        }

        public int Port
        {
            get
            {
                CamPath p = Hub.Pick(this, null);
                if (p == null) p = Hub.LastKnown(this);
                return p != null ? p.Port : 8080;
            }
        }

        public DateTime Seen
        {
            get
            {
                CamPath p = Hub.LastKnown(this);
                return p != null ? p.Seen : DateTime.MinValue;
            }
        }
    }

    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppKey = @"Software\GuckerlHelper";
        const string Name = "GuckerlHelper";

        public static bool IsOn()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(Name) != null;
            }
            catch (Exception) { return false; }
        }

        /// <summary>The program file carries its version in the name ("GuckerlHelper-1.19.2.exe"), so an update makes a
        /// new file. When the autostart entry points to a file of the same folder that no longer exists, it is changed to
        /// this file.</summary>
        public static void FollowRename()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    string v = k == null ? null : k.GetValue(Name) as string;
                    if (string.IsNullOrEmpty(v)) return;
                    string path;
                    if (v.StartsWith("\""))
                    {
                        int end = v.IndexOf('"', 1);
                        if (end < 2) return;
                        path = v.Substring(1, end - 1);
                    }
                    else path = v.Split(' ')[0];
                    string current = Application.ExecutablePath;
                    if (string.Equals(path, current, StringComparison.OrdinalIgnoreCase) || File.Exists(path)) return;
                    if (!Path.GetFileName(path).StartsWith("GuckerlHelper", StringComparison.OrdinalIgnoreCase)) return;
                    if (!string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(current), StringComparison.OrdinalIgnoreCase)) return;
                    k.SetValue(Name, "\"" + current + "\" --minimized");
                }
            }
            catch (Exception) { }
        }

        public static void Set(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(Name, "\"" + Application.ExecutablePath + "\" --minimized");
                    else k.DeleteValue(Name, false);
                }
            }
            catch (Exception) { }
        }

        public static bool Asked()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppKey))
                    return k != null && k.GetValue("AutostartAsked") != null;
            }
            catch (Exception) { return false; }
        }

        public static void MarkAsked()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppKey))
                    k.SetValue("AutostartAsked", 1);
            }
            catch (Exception) { }
        }
    }

    static class Hub
    {
        public static int UdpPort = 9876;     // where the phones announce themselves (--udp-port changes it)
        public static int HttpPort = 9000;
        public static string UdpError;
        public static string HttpError;
        public static int Redirects;        // browser or media sources of OBS that connected (the preview does not count)
        public static bool DirectMode;      // true = redirect to the phone without switching; not saved: every start begins with switching
        /// <summary>The sound in the page for OBS. An audio element buffers a live stream like a file (seconds, and it never
        /// catches up again), so the page plays the sound itself with Web Audio and a small buffer of about 120 ms: what is
        /// further ahead than that is dropped, so the delay cannot grow. AAC is decoded with WebCodecs; where that is not
        /// available the audio element is the fallback. The whole text uses single quotes only (it sits in a C# string).</summary>
        const string AudioScript = @"
(function () {
  var fb = document.getElementById('fb'), ctx = null, next = 0, lead = 0.12, started = false, dead = false;
  function fallback() { if (dead) return; dead = true; fb.src = 'audio'; var p = fb.play(); if (p && p.catch) p.catch(function () {}); }
  var AC = window.AudioContext || window.webkitAudioContext;
  if (!window.fetch || !AC || !window.ReadableStream) { fallback(); return; }
  try { ctx = new AC({ sampleRate: 48000, latencyHint: 'interactive' }); } catch (e) { try { ctx = new AC(); } catch (e2) { fallback(); return; } }
  function wake() { if (ctx.state !== 'running') ctx.resume(); }
  ['click', 'keydown', 'touchstart'].forEach(function (n) { window.addEventListener(n, wake); });
  wake();
  function play(f, rate) {
    var now = ctx.currentTime;
    var keep = Math.floor((lead + 0.2) * rate);
    if (f.length > keep) { f = f.subarray(f.length - keep); next = 0; }
    if (next < now + 0.01) {
      if (started && ctx.state === 'running') lead = Math.min(0.6, lead + 0.04);
      next = now + lead;
    } else if (next > now + lead + 0.2) {
      return;
    }
    started = true;
    var b = ctx.createBuffer(1, f.length, rate);
    b.getChannelData(0).set(f);
    var s = ctx.createBufferSource();
    s.buffer = b; s.connect(ctx.destination); s.start(next);
    next += b.duration;
  }
  function wav(rd) {
    var head = new Uint8Array(44), hl = 0, carry = null, rate = 48000;
    function pump() {
      return rd.read().then(function (x) {
        if (x.done) return;
        var d = x.value, o = 0;
        if (hl < 44) {
          var n = Math.min(44 - hl, d.length);
          head.set(d.subarray(0, n), hl); hl += n; o = n;
          if (hl === 44) { rate = (head[24] | (head[25] << 8) | (head[26] << 16)) >>> 0; if (rate < 8000 || rate > 96000) rate = 48000; }
        }
        if (o < d.length) {
          var rest = d.subarray(o);
          if (carry) { var m = new Uint8Array(carry.length + rest.length); m.set(carry); m.set(rest, carry.length); rest = m; carry = null; }
          var even = rest.length & ~1;
          if (even < rest.length) carry = rest.slice(even);
          if (even > 0) {
            var i16 = new Int16Array(rest.slice(0, even).buffer), f = new Float32Array(i16.length);
            for (var i = 0; i < i16.length; i++) f[i] = i16[i] / 32768;
            play(f, rate);
          }
        }
        return pump();
      });
    }
    return pump();
  }
  var rates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000];
  function aac(rd) {
    if (!window.AudioDecoder || !window.EncodedAudioChunk) { fallback(); return Promise.resolve(); }
    var buf = new Uint8Array(0), t = 0, bad = false;
    var dec = new AudioDecoder({
      output: function (a) {
        var f = new Float32Array(a.numberOfFrames), r = a.sampleRate;
        a.copyTo(f, { planeIndex: 0, format: 'f32-planar' }); a.close(); play(f, r);
      },
      error: function () { bad = true; fallback(); }
    });
    dec.configure({ codec: 'mp4a.40.2', sampleRate: 48000, numberOfChannels: 1 });
    function pump() {
      return rd.read().then(function (x) {
        if (x.done || bad) { try { dec.close(); } catch (e) {} return; }
        var m = new Uint8Array(buf.length + x.value.length); m.set(buf); m.set(x.value, buf.length); buf = m;
        var i = 0;
        while (i + 7 <= buf.length) {
          if (buf[i] !== 0xFF || (buf[i + 1] & 0xF0) !== 0xF0) { i++; continue; }
          var len = ((buf[i + 3] & 3) << 11) | (buf[i + 4] << 3) | (buf[i + 5] >> 5);
          if (len < 7) { i++; continue; }
          if (i + len > buf.length) break;
          var rt = rates[(buf[i + 2] >> 2) & 15] || 48000;
          if (dec.decodeQueueSize < 30) dec.decode(new EncodedAudioChunk({ type: 'key', timestamp: t, data: buf.slice(i, i + len) }));
          t += 1024 * 1e6 / rt; i += len;
        }
        buf = buf.slice(i);
        return pump();
      });
    }
    return pump();
  }
  var clockOff = null;
  function playAt(f, due, rate) {
    var sample = ctx.currentTime - Date.now() / 1000;
    if (clockOff === null || Math.abs(sample - clockOff) > 0.1) { clockOff = sample; next = 0; }
    else clockOff += (sample - clockOff) * 0.02;
    var at = due / 1000 + clockOff - (ctx.baseLatency || 0), speed = 1;
    if (next && Math.abs(next - at) < 0.03) { speed = 1 + Math.max(-0.005, Math.min(0.005, (next - at) * 0.5)); at = next; }
    if (at < ctx.currentTime) { next = 0; return; }
    var b = ctx.createBuffer(1, f.length, rate);
    b.getChannelData(0).set(f);
    var s = ctx.createBufferSource();
    s.buffer = b; s.playbackRate.value = speed; s.connect(ctx.destination); s.start(at);
    next = at + b.duration / speed;
  }
  function timed(rd, packed) {
    var buf = new Uint8Array(0), dec = null, dues = [], t = 0, bad = false;
    function out(f, due, rate) { if (due === 0) { play(f, rate); clockOff = null; } else playAt(f, due, rate); }
    if (packed) {
      // every AAC frame gives one piece of sound, so the times to play them wait in line
      if (!window.AudioDecoder || !window.EncodedAudioChunk) { fallback(); return Promise.resolve(); }
      dec = new AudioDecoder({
        output: function (a) {
          var f = new Float32Array(a.numberOfFrames), r = a.sampleRate;
          a.copyTo(f, { planeIndex: 0, format: 'f32-planar' }); a.close(); out(f, dues.shift() || 0, r);
        },
        error: function () { bad = true; fallback(); }
      });
      dec.configure({ codec: 'mp4a.40.2', sampleRate: 48000, numberOfChannels: 1 });
    }
    function pump() {
      return rd.read().then(function (x) {
        if (x.done || bad) { if (dec) { try { dec.close(); } catch (e) {} } return; }
        var m = new Uint8Array(buf.length + x.value.length); m.set(buf); m.set(x.value, buf.length); buf = m;
        var i = 0;
        while (i + 12 <= buf.length) {
          var v = new DataView(buf.buffer, buf.byteOffset + i, 12);
          var due = v.getUint32(0) * 4294967296 + v.getUint32(4), len = v.getUint32(8);
          if (i + 12 + len > buf.length) break;
          if (dec) {
            dues.push(due);
            dec.decode(new EncodedAudioChunk({ type: 'key', timestamp: t, data: buf.slice(i + 12, i + 12 + len) }));
            t += 1024 * 1e6 / 48000;
          } else {
            var i16 = new Int16Array(buf.slice(i + 12, i + 12 + len).buffer), f = new Float32Array(i16.length);
            for (var k = 0; k < i16.length; k++) f[k] = i16[k] / 32768;
            out(f, due, 48000);
          }
          i += 12 + len;
        }
        buf = buf.slice(i);
        return pump();
      });
    }
    next = 0;
    return pump();
  }
  function start() {
    if (dead) return;
    fetch('audio?ts=1', { cache: 'no-store' }).then(function (r) {
      var type = (r.headers.get('content-type') || '').toLowerCase(), rd = r.body.getReader();
      if (type.indexOf('x-guckerl-audio') >= 0) return timed(rd, type.indexOf('codec=aac') >= 0);
      return (type.indexOf('aac') >= 0 ? aac(rd) : wav(rd));
    }).catch(function () {}).then(function () { if (!dead) setTimeout(start, 1000); });
  }
  start();
})();
";

        /// <summary>Synchronisation of all cameras: picture and sound appear exactly this long after they were recorded,
        /// the same for every phone (0 = off: everything goes out as it arrives).</summary>
        public static volatile int SyncMs = 1500;
        public const int SyncMin = 300, SyncMax = 10000;
        public static int ClampSync(int ms) { return ms <= 0 ? 0 : Math.Max(SyncMin, Math.Min(SyncMax, ms)); }
        public static volatile bool GridOn;         // grid over the preview pictures
        public static volatile bool LevelOn;        // horizontal line over the preview pictures

        public static Action<CamPath> ClassifyHook;   // for tests
        public static readonly Dictionary<string, Cam> Cams = new Dictionary<string, Cam>();

        public static string Slug(string name)
        {
            string n = name.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe")
                .Replace("ü", "ue").Replace("ß", "ss");
            StringBuilder sb = new StringBuilder();
            bool dash = false;
            foreach (char c in n)
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    dash = false;
                }
                else if (!dash && sb.Length > 0)
                {
                    sb.Append('-');
                    dash = true;
                }
            }
            string s = sb.ToString().TrimEnd('-');
            return s.Length == 0 ? "guckerl" : s;
        }

        public static string UrlFor(string slug)
        {
            return "http://localhost:" + HttpPort + "/" + slug + "/";
        }

        public static Cam Find(string segment)
        {
            lock (Cams)
            {
                Cam c;
                return Cams.TryGetValue(Slug(segment), out c) ? c : null;
            }
        }

        public static List<KeyValuePair<string, Cam>> Snapshot()
        {
            lock (Cams)
            {
                return new List<KeyValuePair<string, Cam>>(Cams);
            }
        }

        // ---------- versions ----------

        /// <summary>The version of this program; it is written into Version.cs when the app is built.</summary>
        public static string HelperVersion
        {
            get { return BuildInfo.Version; }
        }

        static int[] ParseVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            string[] p = v.Split('.');
            int major, minor;
            if (p.Length < 2 || !int.TryParse(p[0], out major) || !int.TryParse(p[1], out minor)) return null;
            return new int[] { major, minor };
        }

        /// <summary>
        /// Both parts fit together when major and minor version are the same; the patch number may differ.
        /// </summary>
        /// <returns>1 = fits, -1 = does not fit (or the phone app is too old to report a version), 0 = cannot tell</returns>
        public static int VersionFits(string phoneVersion)
        {
            int[] mine = ParseVersion(BuildInfo.Version);
            if (mine == null) return 0;               // a development build of this program
            int[] theirs = ParseVersion(phoneVersion);
            if (theirs == null) return -1;
            return theirs[0] == mine[0] && theirs[1] == mine[1] ? 1 : -1;
        }

        // ---------- paths ----------

        static bool SameSubnet(IPAddress a, IPAddress b, IPAddress mask)
        {
            byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes(), m = mask.GetAddressBytes();
            for (int i = 0; i < 4; i++)
                if ((x[i] & m[i]) != (y[i] & m[i])) return false;
            return true;
        }

        /// <summary>Tells by the PC's own network adapter whether an address is reached over USB, cable or WLAN.</summary>
        static void Classify(CamPath p)
        {
            p.Kind = "";
            p.Rank = 3;
            if (ClassifyHook != null)
            {
                ClassifyHook(p);
                return;
            }
            try
            {
                IPAddress ip = IPAddress.Parse(p.Ip);
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        if (!SameSubnet(ip, ua.Address, ua.IPv4Mask)) continue;
                        string d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) { p.Kind = "WLAN"; p.Rank = 2; }
                        else if (d.Contains("rndis") || d.Contains("usb") || d.Contains("ncm") || d.Contains("remote ndis")) { p.Kind = "USB"; p.Rank = 0; }
                        else if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                            || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet) { p.Kind = "LAN"; p.Rank = 1; }
                        return;
                    }
                }
            }
            catch (Exception) { }
        }

        public static void Register(string name, string ip, int port)
        {
            Register(name, ip, port, null);
        }

        public static void Register(string name, string ip, int port, string version)
        {
            Register(name, ip, port, version, null);
        }

        public static void Register(string name, string ip, int port, string version, string battery)
        {
            string slug = Slug(name);
            lock (Cams)
            {
                Cam c;
                if (!Cams.TryGetValue(slug, out c))
                {
                    c = new Cam();
                    c.Slug = slug;
                    c.Lens = Settings.Lens(slug);
                    Cams[slug] = c;
                }
                c.Name = name;
                if (!string.IsNullOrEmpty(version)) c.Version = version;
                if (!string.IsNullOrEmpty(battery)) c.Battery = battery;
                CamPath p;
                if (!c.Paths.TryGetValue(ip, out p))
                {
                    p = new CamPath();
                    p.Ip = ip;
                    c.Paths[ip] = p;
                }
                DateTime now = DateTime.Now;
                if (!p.Alive)
                {
                    p.AliveSince = now;
                    Classify(p);
                }
                p.Port = port;
                p.Seen = now;
            }
        }

        /// <summary>A phone got a new name: the old entry leaves the list at once.</summary>
        public static void Rename(string oldSlug, string slug, int lens)
        {
            lock (Cams)
            {
                Cam c;
                if (Cams.TryGetValue(slug, out c)) c.Lens = lens;
                if (Cams.TryGetValue(oldSlug, out c))
                    foreach (CamPath p in c.Paths.Values) p.Seen = DateTime.MinValue;
            }
        }

        public static CamPath LastKnown(Cam c)
        {
            lock (Cams)
            {
                CamPath last = null;
                foreach (CamPath p in c.Paths.Values)
                    if (last == null || p.Seen > last.Seen) last = p;
                return last;
            }
        }

        public static CamPath PathByIp(Cam c, string ip)
        {
            lock (Cams)
            {
                CamPath p;
                return c.Paths.TryGetValue(ip, out p) ? p : null;
            }
        }

        public static string PathLabel(Cam c, string ip)
        {
            CamPath p = PathByIp(c, ip);
            return p != null ? p.Label : ip;
        }

        /// <summary>
        /// The path to use. A better path (USB before cable before WLAN) is taken over only after it has been
        /// reachable for a few seconds, so that the picture does not jump back and forth; a failed or vanished
        /// path is left at once.
        /// </summary>
        public static CamPath Pick(Cam c, string currentIp)
        {
            lock (Cams)
            {
                DateTime now = DateTime.Now;
                CamPath cur = null, best = null;
                foreach (CamPath p in c.Paths.Values)
                {
                    if (!p.Alive || p.FailedUntil > now) continue;
                    if (p.Ip == currentIp) cur = p;
                    if (best == null || p.Rank < best.Rank || (p.Rank == best.Rank && p.Seen > best.Seen)) best = p;
                }
                if (cur != null && best != null && best != cur)
                {
                    bool betterAndStable = best.Rank < cur.Rank && (now - best.AliveSince).TotalSeconds >= 5;
                    return betterAndStable ? best : cur;
                }
                return best;
            }
        }

        public static string ConnectionText(Cam c)
        {
            lock (Cams)
            {
                Relay r = c.Relay;
                string ip = r != null ? r.ActiveIp : "";
                CamPath active = ip.Length > 0 ? PathByIp(c, ip) : null;
                if (active == null) active = Pick(c, null);
                if (active == null) active = LastKnown(c);
                if (active == null) return "–";
                StringBuilder sb = new StringBuilder(active.Label);
                List<string> others = new List<string>();
                foreach (CamPath p in c.Paths.Values)
                    if (p != active && p.Alive) others.Add(p.Kind.Length > 0 ? p.Kind : p.Ip);
                if (others.Count > 0) sb.Append("  (auch: " + string.Join(", ", others.ToArray()) + ")");
                return sb.ToString();
            }
        }

        public static Relay RelayFor(Cam c)
        {
            lock (Cams)
            {
                if (c.Relay == null) c.Relay = new Relay(c);
                return c.Relay;
            }
        }

        // ---------- discovery ----------

        public static void StartUdp()
        {
            Thread t = new Thread(UdpLoop);
            t.IsBackground = true;
            t.Start();
        }

        static void UdpLoop()
        {
            UdpClient u;
            try
            {
                u = new UdpClient();
                u.ExclusiveAddressUse = false;
                u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(IPAddress.Any, UdpPort));
            }
            catch (Exception e)
            {
                UdpError = e.Message;
                return;
            }
            while (true)
            {
                try
                {
                    IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = u.Receive(ref ep);
                    string[] p = Encoding.UTF8.GetString(data).Split('|');
                    if (p.Length < 3 || p[0] != "WIFICAM1") continue;
                    string name = p[1].Trim();
                    if (name.Length == 0) continue;
                    int port;
                    if (!int.TryParse(p[2], out port)) port = 8080;
                    Register(name, ep.Address.ToString(), port, p.Length >= 4 ? p[3].Trim() : null, p.Length >= 5 ? p[4].Trim() : null);
                }
                catch (SocketException)
                {
                    Thread.Sleep(200);
                }
                catch (Exception)
                {
                }
            }
        }

        public static void StartProbe()
        {
            Thread t = new Thread(ProbeLoop);
            t.IsBackground = true;
            t.Start();
        }

        static bool IsPrivate(IPAddress a)
        {
            byte[] b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }

        static void AddTarget(List<string> l, IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(a)) return;
            string s = a.ToString();
            if (!l.Contains(s)) l.Add(s);
        }

        static bool RecentlySeen(string ip)
        {
            lock (Cams)
            {
                foreach (Cam c in Cams.Values)
                {
                    CamPath p;
                    if (c.Paths.TryGetValue(ip, out p) && (DateTime.Now - p.Seen).TotalSeconds < 6) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Also asks the PC's gateways (and DHCP servers) whether a phone answers there: with USB tethering or a hotspot
        /// the phone is the gateway, so it is found even if the broadcast messages do not arrive.
        /// </summary>
        static void ProbeLoop()
        {
            while (true)
            {
                try
                {
                    List<string> targets = new List<string>();
                    foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                        IPInterfaceProperties ipp = ni.GetIPProperties();
                        foreach (GatewayIPAddressInformation g in ipp.GatewayAddresses) AddTarget(targets, g.Address);
                        foreach (IPAddress d in ipp.DhcpServerAddresses) AddTarget(targets, d);
                    }
                    foreach (string ip in targets)
                    {
                        if (!RecentlySeen(ip)) Probe(ip);
                    }
                }
                catch (Exception) { }
                Thread.Sleep(3000);
            }
        }

        static void Probe(string ip)
        {
            try
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create("http://" + ip + ":8080/info");
                r.Proxy = null;
                r.Timeout = 700;
                r.ReadWriteTimeout = 700;
                r.KeepAlive = false;
                using (WebResponse resp = r.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string[] p = sr.ReadToEnd().Split('|');
                    if (p.Length >= 3 && p[0] == "GUCKERL1")
                    {
                        int port;
                        if (!int.TryParse(p[2].Trim(), out port)) port = 8080;
                        if (p[1].Trim().Length > 0) Register(p[1].Trim(), ip, port, p.Length >= 4 ? p[3].Trim() : null, p.Length >= 5 ? p[4].Trim() : null);
                    }
                }
            }
            catch (Exception) { }
        }

        // ---------- web server ----------

        public static void StartHttp()
        {
            try
            {
                HttpListener l = new HttpListener();
                l.Prefixes.Add("http://localhost:" + HttpPort + "/");
                l.Prefixes.Add("http://127.0.0.1:" + HttpPort + "/");
                l.Start();
                Thread t = new Thread(delegate() { HttpLoop(l); });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception e)
            {
                HttpError = e.Message;
            }
        }

        static void HttpLoop(HttpListener l)
        {
            while (true)
            {
                HttpListenerContext c;
                try
                {
                    c = l.GetContext();
                }
                catch (Exception)
                {
                    return;
                }
                Thread t = new Thread(delegate() { Handle(c); });
                t.IsBackground = true;
                t.Start();
            }
        }

        static void Send(HttpListenerContext c, int status, string type, byte[] body)
        {
            c.Response.StatusCode = status;
            c.Response.ContentType = type;
            c.Response.ContentLength64 = body.Length;
            c.Response.OutputStream.Write(body, 0, body.Length);
            c.Response.Close();
        }

        static int QueryFps(HttpListenerContext c)
        {
            int n;
            string v = c.Request.QueryString["fps"];
            return v != null && int.TryParse(v, out n) && n > 0 && n <= 1000 ? n : 0;
        }

        static void Handle(HttpListenerContext c)
        {
            try
            {
                string rest = c.Request.RawUrl.TrimStart('/');
                int i = rest.IndexOfAny(new char[] { '/', '?' });
                string seg = i < 0 ? rest : rest.Substring(0, i);
                string tail = i < 0 ? "" : rest.Substring(i);
                string query = "";
                int q = tail.IndexOf('?');
                if (q >= 0)
                {
                    query = tail.Substring(q);
                    tail = tail.Substring(0, q);
                }
                seg = Uri.UnescapeDataString(seg);

                if (seg == "_status")
                {
                    Send(c, 200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(StatusText()));
                    return;
                }

                Cam cam = seg.Length == 0 ? null : Find(seg);
                if (cam == null)
                {
                    Send(c, seg.Length == 0 ? 200 : 404, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(IndexPage(seg)));
                    return;
                }

                bool preview = c.Request.Headers["X-Guckerl-Preview"] != null;
                if (DirectMode)
                {
                    CamPath p = Pick(cam, null);
                    if (p == null)
                    {
                        Send(c, 503, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Kamera nicht erreichbar."));
                        return;
                    }
                    if (!preview) Interlocked.Increment(ref Redirects);
                    c.Response.StatusCode = 302;
                    c.Response.RedirectLocation = "http://" + p.Ip + ":" + p.Port + (tail.Length == 0 ? "/" : tail) + query;
                    c.Response.Close();
                    return;
                }

                Relay relay = RelayFor(cam);
                string t = tail.TrimEnd('/');
                if (tail.Length == 0)
                {
                    c.Response.StatusCode = 302;
                    c.Response.RedirectLocation = "/" + cam.Slug + "/" + query;
                    c.Response.Close();
                }
                else if (t.Length == 0)
                {
                    if (!preview) Interlocked.Increment(ref Redirects);
                    string page = "<!doctype html><meta charset=utf-8><title>" + WebUtility.HtmlEncode(cam.Name) + "</title>"
                        + "<body style='margin:0;background:#000'><img src='video' style='width:100vw;height:100vh;object-fit:contain'>"
                        + "<audio id='fb' autoplay></audio><script>" + AudioScript + "</script></body>";
                    Send(c, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(page));
                }
                else if (t == "/video")
                {
                    if (!preview) Interlocked.Increment(ref Redirects);
                    relay.ServeVideo(c, QueryFps(c));
                }
                else if (t == "/audio")
                {
                    relay.ServeAudio(c, c.Request.QueryString["ts"] == "1");
                }
                else if (t == "/snapshot")
                {
                    byte[] jpg = relay.Snapshot(4000);
                    if (jpg == null) Send(c, 503, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("kein Bild"));
                    else Send(c, 200, "image/jpeg", jpg);
                }
                else
                {
                    CamPath p = Pick(cam, null);
                    if (p == null)
                    {
                        Send(c, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("nicht gefunden"));
                        return;
                    }
                    c.Response.StatusCode = 302;
                    c.Response.RedirectLocation = "http://" + p.Ip + ":" + p.Port + tail + query;
                    c.Response.Close();
                }
            }
            catch (Exception)
            {
                try { c.Response.Abort(); } catch (Exception) { }
            }
        }

        static string StatusText()
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, Cam> kv in Snapshot())
            {
                Cam c = kv.Value;
                Relay r = c.Relay;
                sb.Append(kv.Key + " | " + c.Name + " | active=" + (r != null ? r.ActiveIp : "") + " | state="
                    + (r != null ? r.State : "none") + " | sync=" + (r != null ? r.SyncNote() : "") + " | paths:");
                lock (Cams)
                {
                    foreach (CamPath p in c.Paths.Values)
                        sb.Append(" " + p.Ip + ":" + p.Port + "(" + p.Kind + ",rank" + p.Rank + ",alive=" + p.Alive
                            + ",failed=" + (p.FailedUntil > DateTime.Now) + ")");
                }
                sb.Append("\n");
            }
            return sb.ToString();
        }

        static string IndexPage(string missing)
        {
            StringBuilder sb = new StringBuilder("<!doctype html><meta charset=utf-8><title>Guckerl Helper</title>"
                + "<body style='font-family:sans-serif;background:#111;color:#eee'><h2>Guckerl Helper</h2>");
            if (missing.Length > 0)
                sb.Append("<p>Keine Kamera mit dem Namen &quot;" + WebUtility.HtmlEncode(missing) + "&quot; gefunden.</p>");
            sb.Append("<p>Gefundene Kameras:</p><ul>");
            foreach (KeyValuePair<string, Cam> kv in Snapshot())
                sb.Append("<li><a style='color:#80d8ff' href='/" + kv.Key + "/'>" + WebUtility.HtmlEncode(kv.Value.Name)
                    + "</a> (" + WebUtility.HtmlEncode(ConnectionText(kv.Value)) + ")</li>");
            sb.Append("</ul>");
            return sb.ToString();
        }
    }

    static class Frames
    {
        static string ReadLine(Stream s)
        {
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                if (b == 10) break;
                if (b != 13) sb.Append((char)b);
                if (sb.Length > 2000) return null;
            }
            return sb.ToString();
        }

        /// <summary>Reads the next JPEG from a multipart MJPEG stream; null when the stream has ended.</summary>
        public static byte[] Read(Stream s)
        {
            long timeUs;
            return Read(s, out timeUs);
        }

        /// <param name="timeUs">when the picture was taken, on the phone's clock (0 = the phone does not say)</param>
        public static byte[] Read(Stream s, out long timeUs)
        {
            timeUs = 0;
            int len = -1;
            while (true)
            {
                string line = ReadLine(s);
                if (line == null) return null;
                if (line.Length == 0)
                {
                    if (len >= 0) break;
                    continue;
                }
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(line.Substring(15).Trim(), out len);
                else if (line.StartsWith("X-Guckerl-Time:", StringComparison.OrdinalIgnoreCase))
                    long.TryParse(line.Substring(15).Trim(), out timeUs);
            }
            if (len <= 0 || len > 8000000) return null;
            byte[] buf = new byte[len];
            int off = 0;
            while (off < len)
            {
                int n = s.Read(buf, off, len - off);
                if (n <= 0) return null;
                off += n;
            }
            return buf;
        }

        public static bool ReadFully(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) return false;
                off += n;
            }
            return true;
        }
    }

    /// <summary>
    /// Pulls one camera's picture and sound from the best path and hands them to any number of local viewers (OBS,
    /// the preview). When the path fails or a better one appears it reconnects on its own, the viewers stay connected.
    /// </summary>
    class Relay
    {
        readonly Cam cam;
        readonly object frameLock = new object();
        byte[] frame;
        long seq;

        public volatile string State = "idle";          // idle, connecting, ok
        public volatile string ActiveIp = "";
        public volatile PreviewStats Stats = new PreviewStats();
        public volatile int LastFrameTick = Environment.TickCount;

        readonly object viewerLock = new object();
        readonly Dictionary<int, int> viewerFps = new Dictionary<int, int>();   // viewer id -> wanted fps (0 = unlimited)
        int nextViewerId;
        DateTime lastViewerLeft = DateTime.Now;
        Thread videoThread;

        readonly object audioLock = new object();
        readonly List<BlockingCollection<byte[]>> audioClients = new List<BlockingCollection<byte[]>>();
        Thread audioThread;
        volatile byte[] wavHeader;
        volatile string audioType;      // what the phone delivers: "audio/wav" or "audio/aac" (null = not known yet)

        readonly LensFix lensFix = new LensFix();

        public Relay(Cam cam)
        {
            this.cam = cam;
        }

        // ---------- video ----------

        int AddViewer(int fps)
        {
            lock (viewerLock)
            {
                int id = ++nextViewerId;
                viewerFps[id] = fps;
                if (videoThread == null)
                {
                    videoThread = new Thread(VideoLoop);
                    videoThread.IsBackground = true;
                    videoThread.Start();
                }
                return id;
            }
        }

        void RemoveViewer(int id)
        {
            lock (viewerLock)
            {
                viewerFps.Remove(id);
                lastViewerLeft = DateTime.Now;
            }
        }

        int ViewerCount
        {
            get { lock (viewerLock) { return viewerFps.Count; } }
        }

        bool NoViewersForAWhile()
        {
            lock (viewerLock) { return viewerFps.Count == 0 && (DateTime.Now - lastViewerLeft).TotalSeconds > 5; }
        }

        int lastWanted;

        /// <summary>
        /// The phone sends what the most demanding viewer wants (0 = unlimited). While nobody is connected for a
        /// moment (a viewer reconnecting) the last rate is kept, so that the connection to the phone is not restarted.
        /// </summary>
        int WantedFps()
        {
            lock (viewerLock)
            {
                if (viewerFps.Count == 0) return lastWanted;
                int max = 0;
                bool unlimited = false;
                foreach (int f in viewerFps.Values)
                {
                    if (f == 0) unlimited = true;
                    if (f > max) max = f;
                }
                lastWanted = unlimited ? 0 : max;
                return lastWanted;
            }
        }

        void PublishNow(byte[] f)
        {
            lock (frameLock)
            {
                frame = f;
                seq++;
                Monitor.PulseAll(frameLock);
            }
            LastFrameTick = Environment.TickCount;
        }

        // ---------- synchronisation ----------
        // Every picture and every piece of sound carries the time it was recorded on the phone's clock. The helper
        // measures how far that clock is from the PC's and lets everything out at "recorded + Hub.SyncMs". So all phones
        // are equally late, whatever their network does, and stay in step with each other.

        [DllImport("winmm.dll")]
        static extern uint timeBeginPeriod(uint ms);

        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long NowMs() { return clock.ElapsedMilliseconds; }
        static long NowUs() { return clock.Elapsed.Ticks / 10; }

        class Timed
        {
            public long T;          // capture time on the phone's clock, microseconds
            public byte[] F;
        }

        readonly object offsetLock = new object();
        readonly Queue<long[]> offsets = new Queue<long[]>();      // {round trip, phone clock - PC clock}
        long offsetUs;
        volatile bool offsetKnown;
        Thread clockThread;
        long waitSince = -1;

        /// <summary>Sync on, but the phone app is too old to say when something was recorded.</summary>
        public volatile bool Unsynced;
        int late;                       // pieces that arrived after they should have been shown
        int lastLateTick;

        public string SyncNote()
        {
            if (Hub.SyncMs <= 0 || State != "ok") return "";
            if (Unsynced) return "nicht synchron";     // an old app: the red version warning says what to do
            if (late > 0 && Environment.TickCount - lastLateTick < 10000) return "kommt zu spät: Puffer erhöhen";
            return offsetKnown ? "synchron" : "Uhr wird abgeglichen";
        }

        void NoteLate()
        {
            Interlocked.Increment(ref late);
            lastLateTick = Environment.TickCount;
        }

        /// <summary>When something recorded at this phone time has to appear, on the PC's clock in milliseconds.</summary>
        double Due(long captureUs)
        {
            lock (offsetLock) { return (captureUs - offsetUs) / 1000.0 + Hub.SyncMs; }
        }

        /// <summary>Like NTP: ask the phone for its time; the answer with the shortest round trip is the most exact.</summary>
        void MeasureClock(CamPath path)
        {
            try
            {
                using (TcpClient tcp = new TcpClient())
                {
                    IAsyncResult a = tcp.BeginConnect(path.Ip, path.Port, null, null);
                    if (!a.AsyncWaitHandle.WaitOne(700)) return;
                    tcp.EndConnect(a);
                    tcp.NoDelay = true;
                    NetworkStream n = tcp.GetStream();
                    n.ReadTimeout = 700;
                    byte[] ask = Encoding.ASCII.GetBytes("GET /time HTTP/1.1\r\nHost: phone\r\n\r\n");
                    byte[] buf = new byte[512];
                    long t0 = NowUs();
                    n.Write(ask, 0, ask.Length);
                    int len = n.Read(buf, 0, buf.Length);
                    long t1 = NowUs();
                    int got = len;
                    while (got > 0 && got < buf.Length)
                    {
                        len = n.Read(buf, got, buf.Length - got);
                        if (len <= 0) break;
                        got += len;
                    }
                    string answer = Encoding.ASCII.GetString(buf, 0, Math.Max(0, got));
                    int body = answer.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    long phone;
                    if (body < 0 || !long.TryParse(answer.Substring(body + 4).Trim(), out phone) || t1 - t0 > 500000) return;
                    AddOffset(t1 - t0, phone - (t0 + t1) / 2);
                }
            }
            catch (Exception) { }
        }

        void AddOffset(long roundTrip, long offset)
        {
            lock (offsetLock)
            {
                // the phone was restarted (or another phone took over the name): the old measurements are worthless
                if (offsets.Count > 0 && Math.Abs(offset - offsetUs) > 1000000) offsets.Clear();
                offsets.Enqueue(new long[] { roundTrip, offset });
                while (offsets.Count > 30) offsets.Dequeue();
                long best = long.MaxValue;
                foreach (long[] o in offsets)
                    if (o[0] <= best) { best = o[0]; offsetUs = o[1]; }
                offsetKnown = true;
            }
        }

        void ClockLoop()
        {
            int count = 0;
            while (true)
            {
                string ip = ActiveIp;
                CamPath path = ip.Length > 0 ? Hub.PathByIp(cam, ip) : null;
                if (path == null || Hub.SyncMs <= 0) { count = 0; Thread.Sleep(200); continue; }
                MeasureClock(path);
                Thread.Sleep(++count < 10 ? 50 : 1000);
            }
        }

        readonly object qLock = new object();
        readonly Queue<Timed> queue = new Queue<Timed>();
        Thread playThread;
        long lastCapture;

        void Publish(byte[] f, long captureUs)
        {
            Unsynced = captureUs <= 0 && lastCapture == 0;
            if (Hub.SyncMs <= 0 || Unsynced)
            {
                lock (qLock) { queue.Clear(); }
                PublishNow(f);
                return;
            }
            if (captureUs <= 0)                                     // the "paused" picture has no time
            {
                // behind the pictures that still wait, so that they do not cover it again
                lock (qLock)
                {
                    if (queue.Count > 0) { queue.Enqueue(new Timed { T = lastCapture, F = f }); return; }
                }
                PublishNow(f);
                return;
            }
            // the phone repeats its last picture while the camera delivers nothing: that one was shown already
            if (captureUs <= lastCapture && lastCapture - captureUs < 5000000) return;
            lastCapture = captureUs;
            if (!offsetKnown)
            {
                if (waitSince < 0) waitSince = NowMs();
                if (NowMs() - waitSince > 3000) PublishNow(f);      // the phone does not answer /time: better any picture
                return;
            }
            lock (qLock)
            {
                queue.Enqueue(new Timed { T = captureUs, F = f });
                while (queue.Count > 1500) queue.Dequeue();     // room for SyncMax at 60 fps and more
                if (playThread == null)
                {
                    playThread = new Thread(PlayLoop);
                    playThread.IsBackground = true;
                    playThread.Start();
                }
            }
        }

        void PlayLoop()
        {
            try { timeBeginPeriod(1); } catch (Exception) { }
            while (true)
            {
                Timed head;
                lock (qLock) { head = queue.Count > 0 ? queue.Peek() : null; }
                if (head == null) { Thread.Sleep(2); continue; }
                double wait = Hub.SyncMs > 0 ? Due(head.T) - NowMs() : 0;
                if (wait > 0.5) { Thread.Sleep(1); continue; }
                lock (qLock)
                {
                    if (queue.Count == 0 || queue.Peek() != head) continue;
                    queue.Dequeue();
                }
                if (wait < -150) NoteLate();                        // showing it now would be out of step
                else PublishNow(head.F);
            }
        }

        void VideoLoop()
        {
            string cur = null;
            while (true)
            {
                if (ViewerCount == 0)
                {
                    if (NoViewersForAWhile())
                    {
                        State = "idle";
                        ActiveIp = "";
                        cur = null;
                    }
                    Thread.Sleep(200);
                    continue;
                }
                CamPath path = Hub.Pick(cam, cur);
                if (path == null)
                {
                    State = "connecting";
                    ActiveIp = "";
                    cur = null;
                    Thread.Sleep(400);
                    continue;
                }
                cur = path.Ip;
                ActiveIp = path.Ip;
                PullVideo(path);
            }
        }

        void PullVideo(CamPath path)
        {
            int fps = WantedFps();
            string url = "http://" + path.Ip + ":" + path.Port + "/video" + (fps > 0 ? "?fps=" + fps : "");
            bool intentional = false;
            int frames = 0;
            long bytes = 0;
            int maxGap = 0;
            int prevTick = Environment.TickCount;
            DateTime since = DateTime.Now;
            State = "connecting";
            lastCapture = 0;
            waitSince = -1;
            if (clockThread == null)
            {
                clockThread = new Thread(ClockLoop);
                clockThread.IsBackground = true;
                clockThread.Start();
            }
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Proxy = null;
                req.KeepAlive = false;
                req.Timeout = 4000;
                req.ReadWriteTimeout = 3500;
                using (WebResponse resp = req.GetResponse())
                using (Stream raw = resp.GetResponseStream())
                using (BufferedStream s = new BufferedStream(raw, 65536))
                {
                    while (true)
                    {
                        long captureUs;
                        byte[] f = Frames.Read(s, out captureUs);
                        if (f == null) break;
                        State = "ok";
                        int now = Environment.TickCount;
                        if (frames > 0 && now - prevTick > maxGap) maxGap = now - prevTick;
                        prevTick = now;
                        bytes += f.Length;
                        frames++;
                        Publish(cam.Lens != 0 ? lensFix.Apply(f, cam.Lens) : f, captureUs);

                        double secs = (DateTime.Now - since).TotalSeconds;
                        if (secs >= 1.0)
                        {
                            PreviewStats st = new PreviewStats();
                            st.Received = (int)Math.Round(frames / secs);
                            st.Mbit = bytes * 8.0 / secs / 1000000.0;
                            st.AvgKb = frames > 0 ? (int)(bytes / frames / 1024) : 0;
                            st.MaxGapMs = maxGap;
                            Stats = st;
                            frames = 0;
                            bytes = 0;
                            maxGap = 0;
                            since = DateTime.Now;
                        }

                        if (NoViewersForAWhile()) { intentional = true; return; }
                        if (WantedFps() != fps) { intentional = true; return; }
                        CamPath best = Hub.Pick(cam, path.Ip);
                        if (best == null || best.Ip != path.Ip) { intentional = true; return; }
                    }
                }
            }
            catch (Exception) { }
            finally
            {
                if (!intentional)
                {
                    // the stream ended or stalled: leave this path for a few seconds
                    lock (Hub.Cams) { path.FailedUntil = DateTime.Now.AddSeconds(5); }
                    State = "connecting";
                    Stats = new PreviewStats();
                }
            }
            if (!intentional) Thread.Sleep(300);
        }

        static readonly byte[] CrLf = new byte[] { 13, 10 };

        public void ServeVideo(HttpListenerContext c, int fps)
        {
            int id = AddViewer(fps);
            try
            {
                HttpListenerResponse r = c.Response;
                r.ContentType = "multipart/x-mixed-replace; boundary=frame";
                r.SendChunked = true;
                r.Headers["Cache-Control"] = "no-cache";
                Stream o = r.OutputStream;
                long last = -1;
                long minGap = fps > 0 ? 1000L / fps : 0;
                long nextDue = 0;
                while (true)
                {
                    byte[] f;
                    long cur;
                    lock (frameLock)
                    {
                        if (seq == last || frame == null) Monitor.Wait(frameLock, 2000);
                        f = frame;
                        cur = seq;
                    }
                    if (f == null) continue;
                    bool fresh = cur != last;
                    last = cur;
                    if (minGap > 0 && fresh)
                    {
                        long now = DateTime.Now.Ticks / TimeSpan.TicksPerMillisecond;
                        if (now < nextDue) continue;
                        nextDue = Math.Max(nextDue, now - minGap) + minGap;
                    }
                    byte[] head = Encoding.ASCII.GetBytes("--frame\r\nContent-Type: image/jpeg\r\nContent-Length: " + f.Length + "\r\n\r\n");
                    o.Write(head, 0, head.Length);
                    o.Write(f, 0, f.Length);
                    o.Write(CrLf, 0, 2);
                    o.Flush();
                }
            }
            catch (Exception) { }
            finally
            {
                RemoveViewer(id);
                try { c.Response.Abort(); } catch (Exception) { }
            }
        }

        public byte[] Snapshot(int waitMs)
        {
            int id = AddViewer(5);
            try
            {
                DateTime end = DateTime.Now.AddMilliseconds(waitMs);
                while (true)
                {
                    lock (frameLock)
                    {
                        if (frame != null && Environment.TickCount - LastFrameTick < 5000) return frame;
                    }
                    if (DateTime.Now > end) return null;
                    Thread.Sleep(50);
                }
            }
            finally
            {
                RemoveViewer(id);
            }
        }

        // ---------- audio ----------

        static byte[] DefaultWavHeader()
        {
            byte[] h = new byte[44];
            Array.Copy(Encoding.ASCII.GetBytes("RIFF"), 0, h, 0, 4);
            h[4] = h[5] = h[6] = h[7] = 0xFF;
            Array.Copy(Encoding.ASCII.GetBytes("WAVEfmt "), 0, h, 8, 8);
            h[16] = 16;
            h[20] = 1;
            h[22] = 1;
            int rate = 48000;
            h[24] = (byte)rate; h[25] = (byte)(rate >> 8); h[26] = (byte)(rate >> 16); h[27] = (byte)(rate >> 24);
            int br = rate * 2;
            h[28] = (byte)br; h[29] = (byte)(br >> 8); h[30] = (byte)(br >> 16); h[31] = (byte)(br >> 24);
            h[32] = 2;
            h[34] = 16;
            Array.Copy(Encoding.ASCII.GetBytes("data"), 0, h, 36, 4);
            h[40] = h[41] = h[42] = h[43] = 0xFF;
            return h;
        }

        public void ServeAudio(HttpListenerContext c, bool wantsTimes)
        {
            BlockingCollection<byte[]> q = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>(), 100);
            int videoId = AddViewer(5);     // keeps the connection to the phone open while someone listens
            lock (audioLock)
            {
                audioClients.Add(q);
                if (audioThread == null)
                {
                    audioThread = new Thread(AudioLoop);
                    audioThread.IsBackground = true;
                    audioThread.Start();
                }
            }
            try
            {
                // the format is what the phone delivers (AAC; WAV from a phone without an AAC encoder or an old app)
                DateTime end = DateTime.Now.AddSeconds(10);
                while (audioType == null && DateTime.Now < end) Thread.Sleep(50);
                string type = audioType ?? "audio/wav";
                if (wantsTimes && audioTimed)
                {
                    // the page for OBS gets the sound at once, each piece with the moment it has to be heard
                    lock (audioLock) { audioClients.Remove(q); timedClients.Add(q); }
                    type = "application/x-guckerl-audio; codec=" + (type == "audio/aac" ? "aac" : "wav");
                }
                c.Response.ContentType = type;
                c.Response.SendChunked = true;
                Stream o = c.Response.OutputStream;
                if (type == "audio/wav")
                {
                    byte[] h = wavHeader ?? DefaultWavHeader();
                    o.Write(h, 0, h.Length);
                    o.Flush();
                }
                while (true)
                {
                    byte[] chunk;
                    if (!q.TryTake(out chunk, 2000)) continue;
                    if (chunk == null) break;       // the phone switched the format: the listener has to reconnect
                    o.Write(chunk, 0, chunk.Length);
                    o.Flush();
                }
            }
            catch (Exception) { }
            finally
            {
                lock (audioLock) { audioClients.Remove(q); timedClients.Remove(q); }
                RemoveViewer(videoId);
                try { c.Response.Abort(); } catch (Exception) { }
            }
        }

        int AudioViewers
        {
            get { lock (audioLock) { return audioClients.Count + timedClients.Count; } }
        }

        readonly List<BlockingCollection<byte[]>> timedClients = new List<BlockingCollection<byte[]>>();
        volatile bool audioTimed;       // the phone sends capture times with the sound
        readonly object audioQLock = new object();
        readonly Queue<Timed> audioQ = new Queue<Timed>();
        Thread audioPlayThread;

        /// <summary>A piece of sound with its capture time. The page for OBS gets it at once with the moment to play it;
        /// every other listener (a media source) gets it at that moment.</summary>
        void AudioIn(long captureUs, byte[] pcm)
        {
            bool sync = Hub.SyncMs > 0;
            if (sync && !offsetKnown) return;
            long due = sync ? (long)((DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds + Due(captureUs) - NowMs()) : 0;
            byte[] framed = new byte[12 + pcm.Length];
            for (int i = 0; i < 8; i++) framed[i] = (byte)(due >> (56 - 8 * i));
            for (int i = 0; i < 4; i++) framed[8 + i] = (byte)(pcm.Length >> (24 - 8 * i));
            Buffer.BlockCopy(pcm, 0, framed, 12, pcm.Length);
            lock (audioLock)
            {
                // sent ahead of time, so a burst after a stall has to fit in: up to 100 pieces of about 20 ms
                foreach (BlockingCollection<byte[]> q in timedClients)
                {
                    byte[] drop;
                    if (q.Count >= q.BoundedCapacity) q.TryTake(out drop);
                    q.TryAdd(framed);
                }
            }
            if (!sync) { Broadcast(pcm); return; }
            lock (audioQLock)
            {
                audioQ.Enqueue(new Timed { T = captureUs, F = pcm });
                while (audioQ.Count > 1200) audioQ.Dequeue();
                if (audioPlayThread == null)
                {
                    audioPlayThread = new Thread(AudioPlayLoop);
                    audioPlayThread.IsBackground = true;
                    audioPlayThread.Start();
                }
            }
        }

        void AudioPlayLoop()
        {
            try { timeBeginPeriod(1); } catch (Exception) { }
            while (true)
            {
                Timed head;
                lock (audioQLock) { head = audioQ.Count > 0 ? audioQ.Peek() : null; }
                if (head == null) { Thread.Sleep(2); continue; }
                double wait = Hub.SyncMs > 0 ? Due(head.T) - NowMs() : 0;
                if (wait > 0.5) { Thread.Sleep(1); continue; }
                lock (audioQLock)
                {
                    if (audioQ.Count == 0 || audioQ.Peek() != head) continue;
                    audioQ.Dequeue();
                }
                if (wait < -150) NoteLate();
                else Broadcast(head.F);
            }
        }

        void Broadcast(byte[] chunk)
        {
            lock (audioLock)
            {
                // A listener that reads too slowly must not build up a delay: about 300 ms of sound may wait at most
                // (8 pieces of 40 ms for WAV, 16 frames of 21 ms for AAC); older pieces are dropped.
                int cap = audioType == "audio/aac" ? 16 : 8;
                if (chunk == null)
                    foreach (BlockingCollection<byte[]> q in timedClients) q.TryAdd(null);
                foreach (BlockingCollection<byte[]> q in audioClients)
                {
                    byte[] drop;
                    while (chunk != null && q.Count >= cap) q.TryTake(out drop);
                    if (!q.TryAdd(chunk))
                    {
                        q.TryTake(out drop);
                        q.TryAdd(chunk);
                    }
                }
            }
        }

        void AudioLoop()
        {
            while (true)
            {
                string ip = ActiveIp;
                CamPath path = ip.Length > 0 ? Hub.PathByIp(cam, ip) : null;
                if (AudioViewers == 0 || path == null)
                {
                    if (AudioViewers == 0) audioType = null;     // the next listener waits for what the phone delivers now
                    Thread.Sleep(300);
                    continue;
                }
                PullAudio(path);
                Thread.Sleep(300);
            }
        }

        void PullAudio(CamPath path)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + path.Ip + ":" + path.Port + "/audio?ts=1");
                req.Proxy = null;
                req.KeepAlive = false;
                req.Timeout = 4000;
                req.ReadWriteTimeout = 3500;
                using (WebResponse resp = req.GetResponse())
                using (Stream raw = resp.GetResponseStream())
                using (BufferedStream s = new BufferedStream(raw, 16384))
                {
                    string ct = (resp.ContentType ?? "").ToLowerInvariant();
                    bool timed = ct.StartsWith("application/x-guckerl-audio");
                    string type = ct.StartsWith("audio/aac") || ct.Contains("codec=aac") ? "audio/aac" : "audio/wav";
                    if (audioType != null && (audioType != type || audioTimed != timed)) Broadcast(null);    // format changed
                    if (!timed && type == "audio/wav")
                    {
                        byte[] h = new byte[44];
                        if (!Frames.ReadFully(s, h, 44)) return;
                        wavHeader = h;
                    }
                    if (timed) wavHeader = null;        // the default header fits: 48 kHz, mono, 16 bit
                    audioTimed = timed;
                    audioType = type;
                    byte[] head = new byte[12];
                    byte[] buf = new byte[3840];
                    while (true)
                    {
                        if (timed)
                        {
                            if (!Frames.ReadFully(s, head, 12)) break;
                            long t = 0;
                            for (int i = 0; i < 8; i++) t = (t << 8) | head[i];
                            int len = (head[8] << 24) | (head[9] << 16) | (head[10] << 8) | head[11];
                            if (len <= 0 || len > 96000) break;
                            byte[] pcm = new byte[len];
                            if (!Frames.ReadFully(s, pcm, len)) break;
                            AudioIn(t, pcm);
                        }
                        else
                        {
                            // an older app: no times, the sound goes straight through
                            int n = s.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            byte[] chunk = new byte[n];
                            Buffer.BlockCopy(buf, 0, chunk, 0, n);
                            Broadcast(chunk);
                        }
                        if (AudioViewers == 0 || ActiveIp != path.Ip) return;
                    }
                }
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Update service for phones that run Guckerl as a kiosk: serves the newest "Guckerl-x.y.z.apk" of the folder "Update"
    /// (next to the program) and a version.json made from it. The version code follows from the file name with the
    /// app's scheme (MAJOR*10000 + MINOR*100 + PATCH). It listens on its own port on all addresses, because the web
    /// server on port 9000 only answers on this PC; the existing firewall rule of the program file covers it.
    /// </summary>
    static class UpdateServer
    {
        public static int Port = 9001;
        public static string Dir;
        public static string Error;
        static readonly System.Text.RegularExpressions.Regex NameRx =
            new System.Text.RegularExpressions.Regex(@"^Guckerl-(\d+)\.(\d+)\.(\d+)\.apk$");
        static string hashPath; static long hashLen; static DateTime hashTime; static string hashValue;

        public static string DefaultDir()
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Update");
        }

        public static void Start()
        {
            try
            {
                if (Dir == null) Dir = DefaultDir();
                Directory.CreateDirectory(Dir);
                TcpListener l = new TcpListener(IPAddress.Any, Port);
                l.Start();
                Thread t = new Thread(delegate()
                {
                    while (true)
                    {
                        TcpClient c;
                        try { c = l.AcceptTcpClient(); }
                        catch (Exception) { return; }
                        Thread w = new Thread(delegate() { Serve(c); });
                        w.IsBackground = true;
                        w.Start();
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch (Exception e)
            {
                Error = e.Message;
            }
        }

        /// <summary>The folders searched for APKs: the folder "Update" and the folder of the program itself.</summary>
        static string[] SearchDirs()
        {
            return new string[] { Dir, Path.GetDirectoryName(Application.ExecutablePath) };
        }

        /// <summary>The newest APK of the folders, or null. versionCode comes from the file name.</summary>
        public static string Newest(out int versionCode)
        {
            versionCode = 0;
            string best = null;
            foreach (string dir in SearchDirs())
            {
                try
                {
                    foreach (string f in Directory.GetFiles(dir, "Guckerl-*.apk"))
                    {
                        System.Text.RegularExpressions.Match m = NameRx.Match(Path.GetFileName(f));
                        if (!m.Success) continue;
                        int code = int.Parse(m.Groups[1].Value) * 10000 + int.Parse(m.Groups[2].Value) * 100 + int.Parse(m.Groups[3].Value);
                        if (code > versionCode) { versionCode = code; best = f; }
                    }
                }
                catch (Exception) { }
            }
            return best;
        }

        static string FindApk(string name)
        {
            foreach (string dir in SearchDirs())
            {
                string f = Path.Combine(dir, name);
                if (File.Exists(f)) return f;
            }
            return null;
        }

        static string Sha256(string path)
        {
            FileInfo fi = new FileInfo(path);
            lock (typeof(UpdateServer))
            {
                if (hashPath == path && hashLen == fi.Length && hashTime == fi.LastWriteTimeUtc) return hashValue;
                using (FileStream fs = File.OpenRead(path))
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder();
                    foreach (byte b in h) sb.Append(b.ToString("x2"));
                    hashPath = path; hashLen = fi.Length; hashTime = fi.LastWriteTimeUtc; hashValue = sb.ToString();
                    return hashValue;
                }
            }
        }

        public static string VersionJson()
        {
            int code;
            string f = Newest(out code);
            if (f == null) return null;
            return "{\"versionCode\":" + code + ",\"file\":\"" + Path.GetFileName(f) + "\",\"sha256\":\"" + Sha256(f) + "\"}";
        }

        static void Reply(Stream s, int status, string type, byte[] body, long length)
        {
            string head = "HTTP/1.1 " + status + (status == 200 ? " OK" : " Not Found") + "\r\nContent-Type: " + type
                + "\r\nContent-Length: " + length + "\r\nConnection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(head);
            s.Write(hb, 0, hb.Length);
            if (body != null) s.Write(body, 0, body.Length);
        }

        static void Serve(TcpClient c)
        {
            try
            {
                c.ReceiveTimeout = 10000;
                c.SendTimeout = 30000;
                using (c)
                using (NetworkStream s = c.GetStream())
                {
                    StreamReader r = new StreamReader(s, Encoding.ASCII);
                    string line = r.ReadLine();
                    string h;
                    while ((h = r.ReadLine()) != null && h.Length > 0) { }
                    string[] p = (line ?? "").Split(' ');
                    if (p.Length < 2 || p[0] != "GET") { Reply(s, 404, "text/plain", new byte[0], 0); return; }
                    string path = p[1];
                    int q = path.IndexOf('?');
                    if (q >= 0) path = path.Substring(0, q);
                    if (path == "/version.json")
                    {
                        string j = VersionJson();
                        if (j == null) { Reply(s, 404, "text/plain", new byte[0], 0); return; }
                        byte[] b = Encoding.UTF8.GetBytes(j);
                        Reply(s, 200, "application/json", b, b.Length);
                        return;
                    }
                    string name = Uri.UnescapeDataString(path.TrimStart('/'));
                    if (!NameRx.IsMatch(name)) { Reply(s, 404, "text/plain", new byte[0], 0); return; }
                    string file = FindApk(name);
                    if (file == null) { Reply(s, 404, "text/plain", new byte[0], 0); return; }
                    using (FileStream fs = File.OpenRead(file))
                    {
                        Reply(s, 200, "application/vnd.android.package-archive", null, fs.Length);
                        byte[] buf = new byte[65536];
                        int n;
                        while ((n = fs.Read(buf, 0, buf.Length)) > 0) s.Write(buf, 0, n);
                    }
                }
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Sets up one phone as a dedicated webcam kiosk over adb: installs the app, makes it device owner, hands over the
    /// address of the update service and, where the phone allows it, switches on "power on when charging".
    /// All adb/fastboot calls live here; the window (KioskSetupForm) only shows the log.
    /// </summary>
    static class KioskSetup
    {
        const string Package = "de.stefan.guckerl";
        const string AdminComponent = "de.stefan.guckerl/.GuckerlAdmin";
        const string PlatformToolsUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

        static string LocalDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GuckerlHelper");
        }

        /// <summary>Finds adb.exe or fastboot.exe: next to the program, in our own folder, in an Android SDK, on the PATH.</summary>
        public static string FindTool(string exeName)
        {
            List<string> dirs = new List<string>();
            dirs.Add(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "platform-tools"));
            dirs.Add(Path.Combine(LocalDir(), "platform-tools"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk\platform-tools"));
            foreach (string v in new string[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            {
                string e = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(e)) dirs.Add(Path.Combine(e, "platform-tools"));
            }
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string d in path.Split(';')) if (d.Trim().Length > 0) dirs.Add(d.Trim());
            foreach (string d in dirs)
            {
                try
                {
                    string f = Path.Combine(d, exeName);
                    if (File.Exists(f)) return f;
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>Downloads Google's platform-tools (adb, fastboot) into the program's own folder in %LOCALAPPDATA%.</summary>
        public static string Download()
        {
            string zip = Path.Combine(Path.GetTempPath(), "guckerl-platform-tools.zip");
            string dir = LocalDir();
            Directory.CreateDirectory(dir);
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
            using (WebClient wc = new WebClient()) wc.DownloadFile(PlatformToolsUrl, zip);
            string target = Path.Combine(dir, "platform-tools");
            if (Directory.Exists(target)) Directory.Delete(target, true);
            System.IO.Compression.ZipFile.ExtractToDirectory(zip, dir);
            File.Delete(zip);
            return Path.Combine(target, "adb.exe");
        }

        public static int Run(string exe, string args, int timeoutMs, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            StringBuilder sb = new StringBuilder();
            using (Process p = Process.Start(psi))
            {
                DataReceivedEventHandler h = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (sb) sb.AppendLine(e.Data);
                };
                p.OutputDataReceived += h;
                p.ErrorDataReceived += h;
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch (Exception) { }
                    output = sb.ToString().Trim() + "\n(keine Antwort innerhalb der Zeit)";
                    return -1;
                }
                p.WaitForExit();
                output = sb.ToString().Trim();
                return p.ExitCode;
            }
        }

        /// <summary>The address of this PC in the home network (the adapter that has a gateway), or null.</summary>
        public static string LanIp()
        {
            string fallback = null;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPInterfaceProperties ip = ni.GetIPProperties();
                    bool gateway = false;
                    foreach (GatewayIPAddressInformation g in ip.GatewayAddresses)
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gateway = true;
                    foreach (UnicastIPAddressInformation u in ip.UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = u.Address.ToString();
                        if (s.StartsWith("169.254.")) continue;
                        if (gateway) return s;
                        if (fallback == null) fallback = s;
                    }
                }
            }
            catch (Exception) { }
            return fallback;
        }

        /// <summary>Adds http:// and the default port 9001 to what was typed.</summary>
        public static string NormalizeUrl(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "";
            if (s.IndexOf("://") < 0) s = "http://" + s;
            string rest = s.Substring(s.IndexOf("://") + 3);
            if (rest.IndexOf(':') < 0 && rest.IndexOf('/') < 0) s += ":" + UpdateServer.Port;
            return s.TrimEnd('/');
        }

        /// <summary>Serials of the phones that adb sees, with their state ("device", "unauthorized", "offline").</summary>
        static List<string[]> Devices(string adb)
        {
            string o;
            Run(adb, "devices", 20000, out o);
            List<string[]> list = new List<string[]>();
            foreach (string line in o.Split('\n'))
            {
                string[] p = line.Trim().Split(new char[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 2 && p[0] != "List" && !p[0].StartsWith("*")) list.Add(p);
            }
            return list;
        }

        static string Prop(string adb, string serial, string name)
        {
            string o;
            Run(adb, "-s " + serial + " shell getprop " + name, 15000, out o);
            return o.Trim();
        }

        public static void Execute(string adb, string fastboot, string apk, string updateUrl, bool powerOn, Action<string> log)
        {
            List<string> manual = new List<string>();
            List<string[]> devs = Devices(adb);
            if (devs.Count == 0)
            {
                log("Kein Handy gefunden. Ist es per USB angeschlossen und USB-Debugging eingeschaltet?");
                return;
            }
            foreach (string[] d in devs)
            {
                if (d[1] == "unauthorized")
                {
                    log("Das Handy wartet auf deine Zustimmung: Auf dem Handy \"USB-Debugging zulassen\" bestätigen und noch einmal auf Einrichten klicken.");
                    return;
                }
            }
            if (devs.Count > 1)
            {
                log("Es sind " + devs.Count + " Handys angeschlossen. Bitte nur eines anschließen und noch einmal versuchen.");
                return;
            }
            string serial = devs[0][0];
            string s = "-s " + serial + " ";
            string manufacturer = Prop(adb, serial, "ro.product.manufacturer");
            string model = Prop(adb, serial, "ro.product.model");
            log("Gefunden: " + manufacturer + " " + model + " (Android " + Prop(adb, serial, "ro.build.version.release") + ")");
            bool samsung = manufacturer.ToLowerInvariant().IndexOf("samsung") >= 0;
            if (samsung)
                log("Knox-Zustand: " + (Prop(adb, serial, "ro.boot.warranty_bit") == "1" ? "ausgelöst (0x1)" : "unverändert (0x0 oder unbekannt)"));

            string o;
            // 1. no accounts: Android refuses to set a device owner otherwise
            Run(adb, s + "shell dumpsys account", 20000, out o);
            int accounts = 0;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(o, @"Accounts:\s*(\d+)"))
                accounts += int.Parse(m.Groups[1].Value);
            if (accounts > 0)
            {
                log("✘ Auf dem Handy ist noch ein Konto angemeldet (" + accounts + "). Entferne es unter Einstellungen > Konten oder setze das Handy zurück und richte es ohne Konto ein. Dann noch einmal Einrichten.");
                return;
            }
            log("✔ Keine Konten auf dem Handy.");

            // 2. install
            log("Installiere Guckerl ...");
            Run(adb, s + "install -r \"" + apk + "\"", 180000, out o);
            if (o.IndexOf("Success") < 0)
            {
                log("✘ Installieren fehlgeschlagen:\n" + o);
                if (o.IndexOf("INSTALL_FAILED_UPDATE_INCOMPATIBLE") >= 0 || o.IndexOf("signatures do not match") >= 0)
                    log("Auf dem Handy ist eine Guckerl-Version mit anderem Schlüssel (z. B. aus F-Droid). Deinstalliere sie dort und versuche es noch einmal.");
                return;
            }
            log("✔ Guckerl installiert.");

            // 3. device owner
            Run(adb, s + "shell dpm set-device-owner " + AdminComponent, 30000, out o);
            if (o.IndexOf("Success") >= 0) log("✔ Guckerl ist jetzt Geräteverwalter (Kiosk).");
            else if (o.IndexOf("already") >= 0 && o.IndexOf("owner") >= 0 && o.IndexOf("accounts") < 0 && o.IndexOf("users") < 0)
                log("• Guckerl war schon Geräteverwalter.");
            else
            {
                log("✘ Geräteverwalter setzen fehlgeschlagen:\n" + o);
                log("Meist liegt es an einem Konto oder zweiten Benutzer auf dem Handy. Zurücksetzen und ohne Konto einrichten hilft.");
                return;
            }

            // 4. update address
            if (updateUrl.Length > 0)
            {
                Run(adb, s + "shell am start -n " + Package + "/.MainActivity --es updateurl " + updateUrl, 30000, out o);
                if (o.IndexOf("Error") < 0) log("✔ Adresse des Update-Dienstes an die App übergeben: " + updateUrl);
                else log("✘ Update-Adresse konnte nicht übergeben werden:\n" + o + "\nDu kannst sie im Menü der App eintragen.");
            }
            else manual.Add("Update-Adresse im Menü der App eintragen (oder hier ausfüllen und noch einmal einrichten).");

            // 5. power on when charging
            if (!powerOn) manual.Add("Einschalten bei Strom wurde nicht eingerichtet (Haken war aus).");
            else if (samsung)
            {
                log("• Samsung: Das Einschalten bei Strom lässt sich hier nicht automatisch einrichten.");
                manual.Add("Einschalten bei Strom (Samsung): Knox-Weg oder lpm-Weg, siehe PLAN-KIOSK-AUTOSTART.md.");
            }
            else if (fastboot == null)
            {
                log("✘ fastboot nicht gefunden, Einschalten bei Strom nicht eingerichtet.");
                manual.Add("Einschalten bei Strom: fastboot fehlt.");
            }
            else PowerOnFastboot(adb, fastboot, serial, log, manual);

            // 6. on some starts of the kiosk the screen does not turn, and only a part of it reacts to touch
            bool touchOk = CheckAndHealTouch(adb, serial, powerOn && !samsung && fastboot != null, log);
            if (!touchOk) manual.Add("Bedienung am Handy prüfen: Reagieren die Knöpfe rechts nicht, einmal die Seitentaste drücken (aus) und wieder einschalten.");

            log("");
            log("=== Fertig ===");
            log("Kiosk und Selbst-Update sind eingerichtet. Guckerl startet jetzt von selbst als Startprogramm.");
            log("Notausgang am Handy: fünfmal in die obere linke Ecke tippen.");
            foreach (string m in manual) log("Noch von Hand: " + m);
            log("Prüfen: Handy herunterfahren, Strom trennen, wieder anstecken. Es soll hochfahren und Guckerl zeigen.");
        }

        /// <summary>
        /// Reads from "adb shell dumpsys input" whether the whole app window takes touches. Returns 1 when it does, 0
        /// when only a part of it does (the screen did not turn with the app), -1 when it cannot be told. Of the app's
        /// windows (dialogs have the same name) the largest one counts.
        /// </summary>
        public static int TouchState(string dumpsysInput)
        {
            System.Text.RegularExpressions.Regex rx = new System.Text.RegularExpressions.Regex(
                @"name=[0-9a-f]+ de\.stefan\.guckerl/de\.stefan\.guckerl\.(?:MainActivity|KioskHome), id=.*?"
                + @" frame=\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\].*?"
                + @" touchableRegion=\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\]");
            long best = 0;
            int state = -1;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(dumpsysInput ?? ""))
            {
                int[] v = new int[8];
                for (int i = 0; i < 8; i++) v[i] = int.Parse(m.Groups[i + 1].Value);
                long frame = (long)(v[2] - v[0]) * (v[3] - v[1]);
                if (frame <= best) continue;
                best = frame;
                long touch = (long)Math.Max(0, Math.Min(v[2], v[6]) - Math.Max(v[0], v[4]))
                    * Math.Max(0, Math.Min(v[3], v[7]) - Math.Max(v[1], v[5]));
                state = touch * 10 >= frame * 9 ? 1 : 0;
            }
            return state;
        }

        static int ReadTouchState(string adb, string serial)
        {
            string o;
            Run(adb, "-s " + serial + " shell dumpsys input", 30000, out o);
            return TouchState(o);
        }

        /// <summary>Checks the touch area and, when only a part of the screen reacts, switches the screen off and on
        /// again (which has cured it), at most twice. Returns true when the whole screen is known to react.</summary>
        public static bool CheckAndHealTouch(string adb, string serial, bool justRebooted, Action<string> log)
        {
            string o;
            log("Prüfe, ob der ganze Bildschirm auf Berührungen reagiert ...");
            if (justRebooted)
                Run(adb, "-s " + serial + " wait-for-device shell \"while [ -z $(getprop sys.boot_completed) ]; do sleep 2; done; sleep 20\"", 150000, out o);
            Run(adb, "-s " + serial + " shell input keyevent 224", 15000, out o);      // screen on
            Thread.Sleep(8000);
            int state = ReadTouchState(adb, serial);
            for (int attempt = 1; state == 0 && attempt <= 2; attempt++)
            {
                log("• Nur ein Teil des Bildschirms reagiert. Schalte den Bildschirm kurz aus und wieder an (Versuch " + attempt + ") ...");
                Run(adb, "-s " + serial + " shell input keyevent 223", 15000, out o);  // screen off
                Thread.Sleep(6000);
                Run(adb, "-s " + serial + " shell input keyevent 224", 15000, out o);
                Thread.Sleep(7000);
                state = ReadTouchState(adb, serial);
            }
            if (state == 1) { log("✔ Der ganze Bildschirm reagiert auf Berührungen."); return true; }
            if (state == 0) log("✘ Es reagiert weiterhin nur ein Teil des Bildschirms. Bei Bedarf \"Kiosk aufheben (USB)\" verwenden.");
            else log("• Die Bedienung ließ sich nicht prüfen (Guckerl nicht im Vordergrund oder unbekannte Android-Ausgabe).");
            return false;
        }

        /// <summary>Emergency exit over USB: gives up the kiosk without touching the phone's screen.</summary>
        public static void Release(string adb, Action<string> log)
        {
            List<string[]> devs = Devices(adb);
            if (devs.Count == 0) { log("Kein Handy gefunden. Ist es per USB angeschlossen und USB-Debugging eingeschaltet?"); return; }
            if (devs.Count > 1) { log("Es sind " + devs.Count + " Handys angeschlossen. Bitte nur eines anschließen."); return; }
            if (devs[0][1] != "device")
            {
                log("Dieser PC ist am Handy nicht für USB-Debugging freigegeben (" + devs[0][1] + ").");
                return;
            }
            string o;
            Run(adb, "-s " + devs[0][0] + " shell am broadcast -n " + Package + "/.KioskReleaseReceiver", 30000, out o);
            if (o.IndexOf("KIOSK_RELEASED") >= 0) log("✔ Kiosk aufgehoben. Das Handy ist wieder ein normales Handy (Guckerl bleibt installiert).");
            else if (o.IndexOf("KIOSK_NOT_ACTIVE") >= 0) log("• Auf diesem Handy ist kein Kiosk aktiv.");
            else log("✘ Aufheben fehlgeschlagen (braucht Guckerl 1.23.2 oder neuer auf dem Handy):\n" + o);
        }

        static void PowerOnFastboot(string adb, string fastboot, string serial, Action<string> log, List<string> manual)
        {
            string o;
            log("Aktiviere Einschalten bei Strom (das Handy startet dabei kurz in den Bootloader neu) ...");
            Run(adb, "-s " + serial + " reboot bootloader", 30000, out o);
            bool found = false;
            for (int i = 0; i < 20 && !found; i++)
            {
                Thread.Sleep(2000);
                Run(fastboot, "devices", 10000, out o);
                found = o.IndexOf(serial) >= 0 || o.IndexOf("fastboot") >= 0;
            }
            if (!found)
            {
                log("✘ Das Handy hat sich nicht im Bootloader gemeldet (fastboot-Treiber?). Es startet vermutlich von selbst wieder.");
                manual.Add("Einschalten bei Strom: Bootloader nicht erreichbar.");
                return;
            }
            Run(fastboot, "oem off-mode-charge 0", 30000, out o);
            bool good = o.IndexOf("OKAY") >= 0 && o.IndexOf("FAILED") < 0;
            string info;
            Run(fastboot, "oem device-info", 30000, out info);
            if (good) log("✔ Befehl vom Handy angenommen. (Ob es wirkt, zeigt der Test mit dem Strom.)");
            else
            {
                log("✘ Das Handy hat den Befehl nicht angenommen:\n" + o);
                manual.Add("Einschalten bei Strom: Befehl abgelehnt (evtl. gesperrter Bootloader oder anderer Befehl nötig).");
            }
            if (info.Length > 0) log("Bootloader-Auskunft:\n" + info);
            Run(fastboot, "reboot", 30000, out o);
            log("Handy startet neu ...");
        }
    }

    /// <summary>Window for KioskSetup: short instructions, a few options, one button, and the log.</summary>
    class KioskSetupForm : Form
    {
        readonly CheckBox power = new CheckBox();
        readonly TextBox url = new TextBox();
        readonly Button run = new Button();
        readonly Button release = new Button();
        readonly TextBox log = new TextBox();
        string apk;

        public KioskSetupForm()
        {
            Text = "Handy als Kiosk einrichten";
            ClientSize = new Size(680, 640);
            MinimumSize = new Size(560, 480);
            StartPosition = FormStartPosition.CenterParent;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            Label info = new Label();
            info.Left = 12; info.Top = 12; info.Width = 650; info.Height = 135;
            info.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            info.Text = "Vorbereitung am Handy (einmalig, das geht nicht automatisch):\r\n"
                + "1.  Handy zurücksetzen und bei der Einrichtung KEIN Konto anlegen (kein Google-Konto, keine SIM nötig).\r\n"
                + "2.  Einstellungen > Über das Telefon > Build-Nummer siebenmal antippen, dann in den Entwickleroptionen\r\n"
                + "     USB-Debugging einschalten.\r\n"
                + "3.  Handy per USB anschließen und \"USB-Debugging zulassen\" bestätigen.\r\n"
                + "4.  Hier auf \"Einrichten\" klicken. Es darf nur ein Handy angeschlossen sein.";
            Controls.Add(info);

            power.Left = 12; power.Top = 152; power.Width = 650;
            power.Text = "Einschalten bei Strom aktivieren (das Handy startet dabei kurz neu; nicht bei Samsung)";
            power.Checked = true;
            Controls.Add(power);

            Label ul = new Label();
            ul.Left = 12; ul.Top = 184; ul.Width = 200; ul.Text = "Adresse des Update-Dienstes:";
            Controls.Add(ul);
            url.Left = 214; url.Top = 180; url.Width = 300;
            string ip = KioskSetup.LanIp();
            url.Text = ip != null ? "http://" + ip + ":" + UpdateServer.Port : "";
            Controls.Add(url);

            Label al = new Label();
            al.Left = 12; al.Top = 214; al.Width = 650;
            al.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            int code;
            apk = UpdateServer.Dir != null ? UpdateServer.Newest(out code) : null;
            al.Text = apk != null ? "Wird installiert: " + Path.GetFileName(apk)
                : "Keine Guckerl-APK gefunden. Lege Guckerl-x.y.z.apk neben das Programm oder in den Update-Ordner (Tray-Menü).";
            if (apk == null) al.ForeColor = Color.Firebrick;
            Controls.Add(al);

            run.Left = 12; run.Top = 242; run.Width = 160; run.Height = 34;
            run.Text = "Einrichten";
            run.Click += delegate { Go(); };
            Controls.Add(run);

            release.Left = 188; release.Top = 242; release.Width = 220; release.Height = 34;
            release.Text = "Kiosk aufheben (USB)";
            release.Click += delegate { ReleaseKiosk(); };
            Controls.Add(release);

            log.Left = 12; log.Top = 288; log.Width = 656; log.Height = 340;
            log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical;
            Controls.Add(log);
        }

        void Say(string text)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(Say), text); } catch (Exception) { } return; }
            log.AppendText(text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n");
        }

        void ReleaseKiosk()
        {
            string adb = KioskSetup.FindTool("adb.exe");
            if (adb == null) { Say("adb wurde nicht gefunden. Klicke einmal auf \"Einrichten\", dann wird der Download angeboten."); return; }
            if (MessageBox.Show(this, "Den Kiosk auf dem angeschlossenen Handy aufheben? Guckerl startet dann nicht mehr von selbst "
                + "und aktualisiert sich nicht mehr automatisch.", "Kiosk aufheben", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question) != DialogResult.Yes) return;
            run.Enabled = false;
            release.Enabled = false;
            log.Clear();
            Thread t = new Thread(delegate()
            {
                try { KioskSetup.Release(adb, Say); }
                catch (Exception e) { Say("✘ Unerwarteter Fehler: " + e.Message); }
                try { BeginInvoke(new Action(delegate { run.Enabled = true; release.Enabled = true; })); } catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void Go()
        {
            if (apk == null) { Say("Es fehlt die APK im Update-Ordner."); return; }
            string adb = KioskSetup.FindTool("adb.exe");
            if (adb == null)
            {
                if (MessageBox.Show(this, "Zum Einrichten wird adb gebraucht (Android platform-tools, ca. 12 MB). Von Google herunterladen?\n\n"
                    + "Quelle: dl.google.com. Die Dateien landen in deinem Benutzerordner (AppData\\Local\\GuckerlHelper).",
                    "adb herunterladen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                try
                {
                    Say("Lade platform-tools herunter ...");
                    Cursor = Cursors.WaitCursor;
                    adb = KioskSetup.Download();
                }
                catch (Exception e) { Say("✘ Herunterladen fehlgeschlagen: " + e.Message); return; }
                finally { Cursor = Cursors.Default; }
            }
            if (MessageBox.Show(this, "Das angeschlossene Handy wird zum reinen Webcam-Gerät: Guckerl wird Startprogramm und bleibt "
                + "im Vordergrund, Sperrbildschirm und Statusleiste werden abgeschaltet. Zurück geht es über den Notausgang "
                + "(fünfmal oben links tippen) oder durch Zurücksetzen.\n\nJetzt einrichten?",
                "Einrichten", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            string fastboot = KioskSetup.FindTool("fastboot.exe");
            string theApk = apk;
            string theUrl = KioskSetup.NormalizeUrl(url.Text);
            bool thePower = power.Checked;
            run.Enabled = false;
            log.Clear();
            Thread t = new Thread(delegate()
            {
                try { KioskSetup.Execute(adb, fastboot, theApk, theUrl, thePower, Say); }
                catch (Exception e) { Say("✘ Unerwarteter Fehler: " + e.Message); }
                try { BeginInvoke(new Action(delegate { run.Enabled = true; })); } catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    /// <summary>Numbers measured on the received stream, refreshed once per second.</summary>
    /// <summary>
    /// Windows Firewall: checks whether it lets this program through and, with the user's consent and the administrator
    /// prompt of Windows, fixes it. Only rules for this one program file are touched.
    /// </summary>
    static class FirewallFix
    {
        const string RuleName = "Guckerl Helper";

        /// <returns>null when the firewall lets the program through; otherwise a short reason</returns>
        public static string Check(string exe)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return null;
                dynamic policy = Activator.CreateInstance(t);
                int profiles = (int)policy.CurrentProfileTypes;        // bit mask: 1 domain, 2 private, 4 public
                bool allowed = false, blocked = false;
                foreach (dynamic rule in policy.Rules)
                {
                    string app = rule.ApplicationName as string;
                    if (app == null || !string.Equals(app, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!(bool)rule.Enabled || (int)rule.Direction != 1) continue;     // 1 = incoming
                    if (((int)rule.Profiles & profiles) == 0) continue;
                    if ((int)rule.Action == 0) blocked = true; else allowed = true;
                }
                if (blocked) return "eine Regel verbietet dem Programm eingehende Verbindungen";
                if (!allowed) return "es gibt keine Regel, die dem Programm eingehende Verbindungen erlaubt";
                return null;
            }
            catch (Exception)
            {
                return null;               // cannot tell: do not bother the user
            }
        }

        /// <summary>The command lines that make the firewall let this program through (for the fix and for tests).</summary>
        public static string[] Commands(string exe)
        {
            return new string[]
            {
                "advfirewall firewall delete rule name=all program=\"" + exe + "\"",
                "advfirewall firewall add rule name=\"" + RuleName + "\" dir=in action=allow program=\"" + exe
                    + "\" enable=yes profile=any"
            };
        }

        static int Run(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit(20000);
                return p.HasExited ? p.ExitCode : -1;
            }
        }

        /// <summary>Runs in the elevated copy of the program (option --fix-firewall).</summary>
        public static int Fix(string exe)
        {
            string[] c = Commands(exe);
            Run(c[0]);                      // removes old rules for this file, including a "block" rule
            return Run(c[1]) == 0 ? 0 : 1;
        }

        /// <summary>Starts this program again with administrator rights (Windows asks the user) and waits.</summary>
        /// <returns>true when the rule was set; false when it failed or the user said no to the Windows prompt</returns>
        public static bool RunElevated()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, "--fix-firewall");
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(60000);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Tabs that are drawn off screen first (WS_EX_COMPOSITED): the values in them are refreshed every few seconds, and
    /// the user should not see the controls being redrawn.
    /// </summary>
    class QuietTabs : TabControl
    {
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000;       // WS_EX_COMPOSITED
                return cp;
            }
        }
    }

    /// <summary>
    /// A small flat tool button with a Windows icon (Segoe Fluent Icons / Segoe MDL2 Assets): no frame, a soft rounded
    /// background on hover and when pressed, and an accent colour while it is switched on.
    /// </summary>
    /// <summary>The divider between the two columns of the main window: a line with a handle whose arrow
    /// folds the settings away or brings them back. The whole strip can be clicked.</summary>
    class FoldBar : Control
    {
        bool folded, hover;
        const int HandleY = 180;    // centre of the handle, from the top: it stays put whatever the window's height is

        public FoldBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Cursor = Cursors.Hand;
        }

        public bool Folded
        {
            get { return folded; }
            set { folded = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : SystemColors.Control);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float mx = Width / 2f, my = HandleY;
            using (Pen line = new Pen(Color.FromArgb(200, 200, 200)))
                g.DrawLine(line, mx, 0, mx, Height);
            Rectangle handle = new Rectangle(0, (int)my - 32, Width - 1, 64);
            using (System.Drawing.Drawing2D.GraphicsPath p = IconButton.Rounded(handle, 5))
            using (Brush fill = new SolidBrush(hover ? Color.FromArgb(254, 226, 194) : Color.FromArgb(232, 232, 232)))
            using (Pen edge = new Pen(hover ? Color.FromArgb(244, 170, 100) : Color.FromArgb(190, 190, 190)))
            {
                g.FillPath(fill, p);
                g.DrawPath(edge, p);
            }
            float d = folded ? 1 : -1;          // '<' while the settings are open, '>' while they are folded away
            using (Pen arrow = new Pen(Color.FromArgb(45, 45, 45), 2f))
                g.DrawLines(arrow, new PointF[] {
                    new PointF(mx - 2.5f * d, my - 6), new PointF(mx + 2.5f * d, my), new PointF(mx - 2.5f * d, my + 6) });
        }
    }

    class IconButton : Control
    {
        static readonly string iconFont = FindIconFont();
        string glyph = "", fallback = "";
        bool on, hover, down;

        public IconButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        static string FindIconFont()
        {
            foreach (string name in new string[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                using (Font f = new Font(name, 10f))
                    if (f.Name == name) return name;
            return null;        // older Windows: plain symbols of Segoe UI Symbol instead
        }

        /// <summary>The icon: a code point of the Windows icon font, and a plain symbol for older Windows.</summary>
        public void SetIcon(string iconGlyph, string fallbackSymbol)
        {
            if (glyph == iconGlyph && fallback == fallbackSymbol) return;
            glyph = iconGlyph;
            fallback = fallbackSymbol;
            Invalidate();
        }

        /// <summary>Switched on: drawn in the accent colour.</summary>
        public bool On
        {
            get { return on; }
            set { if (on != value) { on = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { hover = down = false; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Color.Empty, edge = Color.Empty;
            if (Enabled && on)
            {
                fill = down ? Color.FromArgb(253, 214, 170) : hover ? Color.FromArgb(254, 226, 194) : Color.FromArgb(255, 238, 219);
                edge = Color.FromArgb(244, 170, 100);
            }
            else if (Enabled && down) fill = Color.FromArgb(214, 214, 214);
            else if (Enabled && hover) fill = Color.FromArgb(230, 230, 230);
            if (!fill.IsEmpty)
                using (System.Drawing.Drawing2D.GraphicsPath p = Rounded(r, 5))
                {
                    using (Brush b = new SolidBrush(fill)) g.FillPath(b, p);
                    if (!edge.IsEmpty) using (Pen pen = new Pen(edge)) g.DrawPath(pen, p);
                }
            Color ink = !Enabled ? Color.FromArgb(175, 175, 175) : on ? Color.FromArgb(205, 95, 0) : Color.FromArgb(45, 45, 45);
            string text = iconFont != null ? glyph : fallback;
            using (Font f = iconFont != null ? new Font(iconFont, 11f) : new Font("Segoe UI Symbol", 11f))
                TextRenderer.DrawText(g, text, f, ClientRectangle, ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        internal static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>
    /// A small input field in the style of Windows 11: rounded, white, with a darker line at the bottom that gets the
    /// accent colour while the user types. A unit such as "x" stands behind the text inside the field.
    /// </summary>
    class FluentField : Control
    {
        public readonly TextBox Box = new TextBox();
        readonly string unit;
        readonly string widest;         // the longest text that has to fit
        bool hover;

        public FluentField(string unit, string widest)
        {
            this.unit = unit;
            this.widest = widest;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            Cursor = Cursors.IBeam;
            Box.BorderStyle = BorderStyle.None;
            Box.TextAlign = HorizontalAlignment.Right;
            Box.GotFocus += delegate { Restyle(); };
            Box.LostFocus += delegate { Restyle(); };
            Box.MouseEnter += delegate { hover = true; Restyle(); };
            Box.MouseLeave += delegate { hover = false; Restyle(); };
            Controls.Add(Box);
            Restyle();
            Fit();
        }

        Color Fill
        {
            get
            {
                if (!Enabled) return Color.FromArgb(245, 245, 245);
                return hover && !Box.Focused ? Color.FromArgb(249, 249, 249) : Color.White;
            }
        }

        void Restyle()
        {
            if (Box.BackColor != Fill) Box.BackColor = Fill;
            Invalidate();
        }

        float Unit { get { return Font.Height / 18f; } }       // 1 at 100 % scaling, grows with the font

        /// <summary>The size follows from the font, so it is right at every scaling of Windows.</summary>
        void Fit()
        {
            int pad = (int)Math.Round(5 * Unit);
            int text = TextRenderer.MeasureText(widest, Font, Size.Empty, TextFormatFlags.NoPadding).Width + (int)Math.Round(3 * Unit);
            int unitW = unit.Length == 0 ? 0 : TextRenderer.MeasureText(unit, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            Size = new Size(pad + text + unitW + pad, Box.PreferredHeight + (int)Math.Round(7 * Unit));
            Box.SetBounds(pad, (Height - Box.PreferredHeight) / 2, text, Box.PreferredHeight);
        }

        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Fit(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); hover = false; Restyle(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Restyle(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Restyle(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Box.Focus(); base.OnMouseDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool focus = Enabled && Box.Focused;
            using (System.Drawing.Drawing2D.GraphicsPath p = IconButton.Rounded(new Rectangle(0, 0, Width - 1, Height - 1),
                Math.Max(3, (int)Math.Round(4 * Unit))))
            {
                using (Brush b = new SolidBrush(Fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(213, 213, 213))) g.DrawPath(pen, p);
                if (Enabled)
                {
                    // the line at the bottom follows the round corners
                    float line = focus ? Math.Max(2f, 2 * Unit) : 1f;
                    g.SetClip(new RectangleF(0, Height - line - 0.5f, Width, line + 1));
                    Color c = focus ? Color.FromArgb(0, 95, 184) : Color.FromArgb(134, 134, 134);
                    if (focus) using (Brush b = new SolidBrush(c)) g.FillPath(b, p);
                    using (Pen pen = new Pen(c)) g.DrawPath(pen, p);
                    g.ResetClip();
                }
            }
            int gap = (int)Math.Round(3 * Unit);
            Rectangle u = new Rectangle(Box.Right + gap, Box.Top, Width - Box.Right - gap, Box.Height);
            TextRenderer.DrawText(g, unit, Font, u, Enabled ? Color.FromArgb(96, 96, 96) : Color.FromArgb(160, 160, 160),
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        }
    }

    static class Ui
    {
        /// <summary>A check box whose text wraps inside the given width (an automatic size would cut the text off).</summary>
        public static void FitCheck(CheckBox c, int width)
        {
            c.AutoSize = false;
            int textH = TextRenderer.MeasureText(c.Text, c.Font, new Size(width - 24, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            c.Size = new Size(width, Math.Max(c.Font.Height, textH) + 8);
        }
    }

    /// <summary>A panel that draws without flicker and fully again when its size changes.</summary>
    class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    /// <summary>One switch for the level line: on the PC and on every phone it is either shown or not. The switch on the PC
    /// sets all phones; switching it on a phone switches the PC and with it the other phones.</summary>
    static class LevelSync
    {
        static readonly Dictionary<string, bool> seen = new Dictionary<string, bool>();   // what each phone had last time
        static DateTime last;
        static bool shown;              // the PC's setting at the last round
        static int running;

        /// <summary>Called from the window's timer; looks at the phones every 3 seconds, at once after a change on the PC.</summary>
        public static void Tick()
        {
            if (running > 0 || (Hub.LevelOn == shown && (DateTime.Now - last).TotalSeconds < 3)) return;
            last = DateTime.Now;
            shown = Hub.LevelOn;
            foreach (KeyValuePair<string, Cam> s in Hub.Snapshot())
            {
                if ((DateTime.Now - s.Value.Seen).TotalSeconds >= 12) { lock (seen) seen.Remove(s.Key); continue; }
                string slug = s.Key;
                Cam cam = s.Value;
                Interlocked.Increment(ref running);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { One(slug, cam); }
                    finally { Interlocked.Decrement(ref running); }
                });
            }
        }

        static void One(string slug, Cam cam)
        {
            string state = PhoneControl.Request(cam, "GET", "/control/state");
            if (state == null || !state.StartsWith("enabled=1")) return;
            int at = state.IndexOf("\nlevel=", StringComparison.Ordinal);
            if (at < 0 || at + 7 >= state.Length) return;
            bool phone = state[at + 7] == '1';
            lock (seen)
            {
                bool before;
                if (seen.TryGetValue(slug, out before) && phone != before && phone != Hub.LevelOn)
                {
                    Hub.LevelOn = phone;            // switched on the phone: the PC and the others follow
                    Settings.LevelOn = phone;
                }
                seen[slug] = phone;
            }
            bool want = Hub.LevelOn;
            if (phone != want && PhoneControl.Request(cam, "POST", "/control/set?level=" + (want ? "1" : "0")) != null)
                lock (seen) seen[slug] = want;
        }
    }

    /// <summary>Talks to the phone's remote control (/control/state and /control/set) over the best connection.</summary>
    static class PhoneControl
    {
        /// <returns>the answer text, or null when the phone cannot be reached</returns>
        public static string Request(Cam cam, string method, string pathAndQuery)
        {
            try
            {
                // the best path that is alive; a path the stream relay has marked as failed is still fine for a short
                // command (the relay marks paths after a stalled picture, which says nothing about the remote control)
                CamPath p = null;
                lock (Hub.Cams)
                {
                    foreach (CamPath x in cam.Paths.Values)
                    {
                        if (!x.Alive) continue;
                        if (p == null || x.Rank < p.Rank || (x.Rank == p.Rank && x.Seen > p.Seen)) p = x;
                    }
                }
                if (p == null) return null;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + p.Ip + ":" + p.Port + pathAndQuery);
                req.Method = method;
                req.Proxy = null;
                req.KeepAlive = false;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.Headers["X-Guckerl-Control"] = "1";      // without it the phone refuses (protects against web pages)
                if (method == "POST") req.ContentLength = 0;
                using (WebResponse resp = req.GetResponse())
                using (StreamReader rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return rd.ReadToEnd();
            }
            catch (WebException e)
            {
                HttpWebResponse r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.Forbidden) return "enabled=0\n";
                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static Dictionary<string, string> Parse(string text)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string line in text.Split('\n'))
            {
                int i = line.IndexOf('=');
                if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).TrimEnd('\r');
            }
            return d;
        }
    }

    /// <summary>The settings of the selected phone (camera, resolution, frame rate, quality, screen, zoom, sound, stream)
    /// as a tab of the main window. Every change goes to the phone at once, there is no OK. The panel asks the phone every
    /// few seconds, so what is changed at the phone shows up here too (but never overwrites what the user has just
    /// changed here: a control that was touched in the last seconds keeps its value).</summary>
    class PhonePanel : TableLayoutPanel
    {
        Cam cam;
        public Action<Action> Post;             // runs something on the thread of the window
        public bool Active;                     // the window is shown: only then the phone is asked
        readonly Label status = new Label();
        readonly ComboBox cbCamera = new ComboBox();
        readonly TrackBar sizeSlider = new TrackBar();               // left small, right large
        readonly FluentField sizeField = new FluentField("", "0000");   // the picture's height
        string[] sizeNames = new string[0];                          // as the phone lists them: the largest first
        readonly TrackBar camFps = new TrackBar();                  // one position per rate the app offers
        static readonly int[] CamRates = { 10, 15, 20, 30, 60 };     // as FpsPicker.RATES in the app
        readonly FluentField camFpsField = new FluentField("", "0000");
        readonly TrackBar qualitySlider = new TrackBar();            // low on the left, automatic on the very right
        readonly FluentField qualityField = new FluentField("", "0000");
        string[] qualityNames = new string[0];                       // as the phone lists them: automatic first
        bool qualityFree;                       // the phone takes any value: the slider runs from 25 to 90, then automatic
        const int QualityLow = 25, QualityHigh = 90, QualityAuto = QualityHigh + 1;
        readonly ComboBox cbScreen = new ComboBox();
        readonly TrackBar zoom = new TrackBar();
        readonly FluentField zoomField = new FluentField("", "0000");
        readonly TextBox zoomBox;               // the zoom as a number, can be typed in (the text of zoomField)
        readonly ToolTip zoomTip = new ToolTip();
        readonly CheckBox chkMute = new CheckBox();
        readonly CheckBox chkStream = new CheckBox();
        readonly Button reboot = new Button();
        readonly Button appUpdate = new Button();
        readonly TextBox nameBox = new TextBox();
        readonly Button rename = new Button();
        string phoneName = "";                  // the name the phone reported last
        bool canRename;
        public Action<string> Renamed;          // the new address name, so the window can keep the phone selected
        readonly List<Control> inputs = new List<Control>();
        readonly Dictionary<string, DateTime> touched = new Dictionary<string, DateTime>();
        readonly System.Windows.Forms.Timer zoomTimer = new System.Windows.Forms.Timer();
        readonly object sendLock = new object();
        readonly Dictionary<string, string> pending = new Dictionary<string, string>();
        bool sendRunning, busy, zoomDirty;
        DateTime lastPoll = DateTime.MinValue, settleUntil = DateTime.MinValue;
        double zoomMin = 1, zoomMax = 1;
        double zoomNow = 1;                     // the exact value; the slider only has 100 steps
        int generation;                         // grows with every change of the phone: late answers of the old one are ignored
        int row;

        public PhonePanel()
        {
            DoubleBuffered = true;
            ColumnCount = 2;
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            status.AutoSize = true;
            status.MaximumSize = new Size(370, 0);
            status.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            status.Text = "Wähle links in der Liste eine Kamera aus.";
            status.ForeColor = Color.Gray;
            AddWide(status, false);

            TableLayoutPanel np = new TableLayoutPanel();
            np.ColumnCount = 2;
            np.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            np.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            np.RowCount = 1;
            np.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            np.AutoSize = true;
            np.Margin = new Padding(0);
            nameBox.MaxLength = 40;
            nameBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            rename.Text = "Ändern";
            rename.AutoSize = true;
            rename.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            rename.Anchor = AnchorStyles.Left;
            np.Controls.Add(nameBox, 0, 0);
            np.Controls.Add(rename, 1, 0);
            AddRow("Name", np);
            rename.Click += delegate { Rename(); };
            nameBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Rename(); }
            };

            AddRow("Kamera", cbCamera);
            sizeSlider.Minimum = 0;
            sizeSlider.Maximum = 0;
            sizeSlider.LargeChange = 1;
            sizeSlider.TickStyle = TickStyle.None;
            sizeSlider.AutoSize = false;
            sizeSlider.Height = 26;
            sizeField.Box.MaxLength = 4;
            inputs.Add(sizeSlider);
            inputs.Add(sizeField);
            AddRow("Auflösung", MainForm.Pair(sizeSlider, sizeField));
            camFps.Minimum = 0;
            camFps.Maximum = CamRates.Length - 1;
            camFps.LargeChange = 1;
            camFps.TickStyle = TickStyle.None;
            camFps.AutoSize = false;
            camFps.Height = 26;
            camFpsField.Box.MaxLength = 3;
            inputs.Add(camFps);
            inputs.Add(camFpsField);
            AddRow("FPS", MainForm.Pair(camFps, camFpsField));
            zoomTip.SetToolTip(camFps, "10, 15, 20, 30 oder 60 Bilder pro Sekunde. 60 fällt bei wenig Licht auf 30; unter 30 werden Bilder weggelassen.");
            qualitySlider.Minimum = 0;
            qualitySlider.Maximum = 0;
            qualitySlider.LargeChange = 1;
            qualitySlider.TickStyle = TickStyle.None;
            qualitySlider.AutoSize = false;
            qualitySlider.Height = 26;
            qualityField.Box.MaxLength = 4;
            inputs.Add(qualitySlider);
            inputs.Add(qualityField);
            AddRow("Qualität", MainForm.Pair(qualitySlider, qualityField));
            AddRow("Display", cbScreen);

            zoom.Minimum = 0;
            zoom.Maximum = 100;
            zoom.TickStyle = TickStyle.None;
            zoom.AutoSize = false;
            zoom.Height = 26;
            zoom.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            zoomBox = zoomField.Box;
            zoomBox.MaxLength = 8;
            inputs.Add(zoom);
            inputs.Add(zoomField);
            AddRow("Zoom", MainForm.Pair(zoom, zoomField));

            chkMute.Text = "Ton stumm";
            chkStream.Text = "Stream";
            zoomTip.SetToolTip(chkStream, "Stream senden (aus = Bild pausiert)");
            foreach (CheckBox c in new CheckBox[] { chkMute, chkStream }) inputs.Add(c);
            AddChecks(chkMute, chkStream);

            reboot.Text = "Neustart …";
            reboot.AutoSize = true;
            reboot.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            reboot.Padding = new Padding(8, 2, 8, 2);
            reboot.Enabled = false;
            reboot.Click += delegate { Reboot(); };
            // the update button sits in the window's button row below the list (see UpdateButton), not in this tab
            appUpdate.Visible = false;
            appUpdate.Click += delegate { UpdateApp(); };
            RowCount = row;

            cbCamera.SelectionChangeCommitted += delegate
            {
                if (cbCamera.SelectedIndex < 0) return;
                Touch("camera");
                touched.Remove("size");
                touched.Remove("zoom");
                settleUntil = DateTime.Now.AddSeconds(3);
                sizeSlider.Enabled = sizeField.Enabled = false;
                zoom.Enabled = zoomField.Enabled = false;
                Say("Kamera wird gewechselt …", Color.DimGray);
                Queue("camera", cbCamera.SelectedIndex.ToString());
            };
            // sent when the slider is let go: every change restarts the camera
            sizeSlider.Scroll += delegate { Touch("size"); ShowSize(); };
            sizeSlider.MouseUp += delegate { SendSize(); };
            sizeSlider.KeyUp += delegate { SendSize(); };
            sizeField.Box.Leave += delegate { TypedSize(); };
            sizeField.Box.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TypedSize(); }
            };
            camFps.Scroll += delegate
            {
                Touch("camfps");
                camFpsField.Box.Text = CamRates[camFps.Value].ToString();
                Queue("camfps", CamRates[camFps.Value].ToString());
            };
            camFpsField.Box.Leave += delegate { TypedCamFps(); };
            camFpsField.Box.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TypedCamFps(); }
            };
            qualitySlider.Scroll += delegate { Touch("quality"); ShowQuality(); SendQuality(); };
            qualityField.Box.Leave += delegate { TypedQuality(); };
            qualityField.Box.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TypedQuality(); }
            };
            cbScreen.SelectionChangeCommitted += delegate
            {
                if (cbScreen.SelectedIndex < 0) return;
                Touch("screen");
                Queue("screen", cbScreen.SelectedIndex.ToString());
            };
            chkMute.Click += delegate { Touch("mute"); Queue("mute", chkMute.Checked ? "1" : "0"); };
            chkStream.Click += delegate { Touch("stream"); Queue("stream", chkStream.Checked ? "1" : "0"); };

            // the zoom is sent while the slider is dragged, but at most about seven times a second
            zoomTimer.Interval = 150;
            zoomTimer.Tick += delegate
            {
                if (zoomDirty)
                {
                    zoomDirty = false;
                    Queue("zoom", zoomNow.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                else zoomTimer.Stop();
            };
            zoom.Scroll += delegate
            {
                zoomNow = zoomMin + (zoomMax - zoomMin) * zoom.Value / 100.0;
                SendZoom();
            };
            zoomBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TypedZoom(); zoomBox.SelectAll(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; ShowZoom(true); zoomBox.SelectAll(); }
            };
            zoomBox.Leave += delegate
            {
                // also called when the box is switched off because the phone is gone: then nothing is sent
                if (zoomBox.Enabled) TypedZoom(); else ShowZoom(true);
            };

            SetInputs(false);
            ShowZoom(true);
        }

        /// <summary>A row of the window's own settings below the phone's: it stays usable without a phone.</summary>
        public void AddExtra(string label, Control c)
        {
            int before = inputs.Count;
            AddRow(label, c);
            inputs.RemoveRange(before, inputs.Count - before);
            RowCount = row;
        }

        /// <summary>Several check boxes side by side.</summary>
        public void AddChecks(params CheckBox[] boxes)
        {
            foreach (CheckBox c in boxes)
            {
                c.Font = new Font("Segoe UI", 10f);
                c.AutoSize = true;
                c.Margin = new Padding(3, 3, 6, 3);
            }
            if (checks == null)
            {
                checks = new TableLayoutPanel();
                checks.ColumnCount = 2;
                for (int i = 0; i < 2; i++) checks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
                checks.AutoSize = true;
                AddWide(checks, true);
                checks.Margin = new Padding(0, 4, 0, 4);
                RowCount = row;
            }
            for (int i = 0; i < boxes.Length; i++) checks.Controls.Add(boxes[i], i, checkRows);
            checkRows++;
        }

        TableLayoutPanel checks;            // one grid for all check boxes, so they stand in line
        int checkRows;

        public void AddButtons(params Button[] buttons)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true;
            f.WrapContents = false;
            f.Controls.AddRange(buttons);
            AddWide(f, false);
            RowCount = row;
        }

        public Button RebootButton { get { return reboot; } }

        /// <summary>Sorts the rows by kind: name on top, then all sliders, the drop-down lists, the check boxes, the buttons.
        /// Rows of one kind keep the order in which they were added.</summary>
        public void GroupRows()
        {
            SuspendLayout();
            List<Control[]>[] groups = new List<Control[]>[5];
            for (int i = 0; i < groups.Length; i++) groups[i] = new List<Control[]>();
            for (int r = 0; r < row; r++)
            {
                Control first = GetControlFromPosition(0, r), second = GetControlFromPosition(1, r);
                if (first == null) continue;
                Control main = second == null || second == first ? first : second;
                int kind = main is ComboBox ? 2 : Holds(main, typeof(TrackBar)) ? 1 : Holds(main, typeof(CheckBox)) ? 3
                    : main == status || Holds(main, typeof(TextBox)) ? 0 : 4;
                groups[kind].Add(new Control[] { first, main == first ? null : main });
            }
            Controls.Clear();
            int at = 0;
            foreach (List<Control[]> group in groups)
                foreach (Control[] pair in group)
                {
                    Controls.Add(pair[0], 0, at);
                    if (pair[1] != null) Controls.Add(pair[1], 1, at);
                    else SetColumnSpan(pair[0], 2);
                    at++;
                }
            ResumeLayout(true);
        }

        static bool Holds(Control c, Type kind)
        {
            if (kind.IsInstanceOfType(c)) return true;
            foreach (Control child in c.Controls) if (Holds(child, kind)) return true;
            return false;
        }

        void AddRow(string label, Control c)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            // centred in the row, the words would sit higher than the text inside the control beside them: a drop-down
            // list draws its text lower than an input field does (measured in pixels at 100 %, grows with the font)
            float unit = l.PreferredHeight / 19f;
            l.Margin = new Padding(3, (int)Math.Round((c is ComboBox ? 10 : 4) * unit), 8, 0);
            Controls.Add(l, 0, row);
            ComboBox box = c as ComboBox;
            if (box != null)
            {
                box.DropDownStyle = ComboBoxStyle.DropDownList;
                inputs.Add(box);
                combos.Add(box);
            }
            c.Anchor = box != null ? AnchorStyles.Left : AnchorStyles.Left | AnchorStyles.Right;
            c.Margin = new Padding(3, 2, 3, 2);
            Controls.Add(c, 1, row);
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row++;
        }

        readonly List<ComboBox> combos = new List<ComboBox>();

        /// <summary>All drop-down lists are equally wide: as wide as the longest entry of any of them.</summary>
        public void FitCombos()
        {
            if (combos.Count == 0) return;
            float unit = combos[0].Font.Height / 18f;
            int text = 0;
            foreach (ComboBox box in combos)
                foreach (object item in box.Items) text = Math.Max(text, TextRenderer.MeasureText(item.ToString(), box.Font).Width);
            int w = Math.Max((int)(140 * unit), text + SystemInformation.VerticalScrollBarWidth + (int)(6 * unit));
            foreach (ComboBox box in combos)
                if (box.Parent != null && box.Parent.Width > box.Left + 100) w = Math.Min(w, box.Parent.Width - box.Left - 4);
            foreach (ComboBox box in combos)
            {
                if (box.Width != w) box.Width = w;
                if (box.DropDownWidth != w) box.DropDownWidth = w;
            }
        }

        void AddWide(Control c, bool stretch)
        {
            c.Anchor = stretch ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;
            c.Margin = new Padding(3, 2, 3, 2);
            Controls.Add(c, 0, row);
            SetColumnSpan(c, 2);
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row++;
        }

        void Touch(string key) { touched[key] = DateTime.Now; }

        bool Fresh(string key)
        {
            DateTime t;
            return touched.TryGetValue(key, out t) && (DateTime.Now - t).TotalSeconds < 4;
        }

        int qualitySent = -1;                   // the slider position the phone has

        string QualityAt(int pos) { return qualityNames[qualityNames.Length - 1 - pos]; }

        /// <summary>"Hoch (90)" shows as 90, the automatic entry as "Auto".</summary>
        static string QualityShort(string name)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"\((\d+)\)");
            return m.Success ? m.Groups[1].Value : name.Length == 0 ? "" : "Auto";
        }

        void FillQualities(string list, int index)
        {
            qualityFree = false;
            qualityNames = list.Length == 0 ? new string[0] : list.Split('|');
            if (qualitySlider.Minimum != 0) qualitySlider.Minimum = 0;
            int max = Math.Max(0, qualityNames.Length - 1);
            if (qualitySlider.Maximum != max) qualitySlider.Maximum = max;
            qualitySent = index >= 0 && index < qualityNames.Length ? qualityNames.Length - 1 - index : -1;
            int pos = qualitySent >= 0 ? qualitySent : max;
            if (qualitySlider.Value != pos) qualitySlider.Value = pos;
            if (!qualityField.Box.Focused) ShowQuality();
        }

        /// <summary>A phone that takes any value (0 = automatic).</summary>
        void FillQualityValue(int value)
        {
            qualityFree = true;
            if (qualitySlider.Maximum != QualityAuto) qualitySlider.Maximum = QualityAuto;
            if (qualitySlider.Minimum != QualityLow) qualitySlider.Minimum = QualityLow;
            qualitySlider.LargeChange = 5;
            int pos = value <= 0 ? QualityAuto : Math.Max(QualityLow, Math.Min(QualityHigh, value));
            qualitySent = pos;
            if (qualitySlider.Value != pos) qualitySlider.Value = pos;
            if (!qualityField.Box.Focused) ShowQuality();
        }

        void ShowQuality()
        {
            if (qualityFree)
            {
                string shown = qualitySlider.Value == QualityAuto ? "Auto" : qualitySlider.Value.ToString();
                if (qualityField.Box.Text != shown) qualityField.Box.Text = shown;
                zoomTip.SetToolTip(qualitySlider, "Bildqualität 25 bis 90, ganz rechts automatisch");
                return;
            }
            string name = qualityNames.Length == 0 ? "" : QualityAt(qualitySlider.Value);
            string t = QualityShort(name);
            if (qualityField.Box.Text != t) qualityField.Box.Text = t;
            if (zoomTip.GetToolTip(qualitySlider) != name) zoomTip.SetToolTip(qualitySlider, name);
        }

        void SendQuality()
        {
            if (!qualitySlider.Enabled || (!qualityFree && qualityNames.Length == 0) || qualitySlider.Value == qualitySent) return;
            qualitySent = qualitySlider.Value;
            Touch("quality");
            if (qualityFree) Queue("qvalue", (qualitySlider.Value == QualityAuto ? 0 : qualitySlider.Value).ToString());
            else Queue("quality", (qualityNames.Length - 1 - qualitySlider.Value).ToString());
        }

        /// <summary>"auto" or a number; an old app gets the nearest fixed quality.</summary>
        void TypedQuality()
        {
            if (qualityFree && qualitySlider.Enabled)
            {
                string typed = qualityField.Box.Text.Trim();
                int n;
                if (typed.StartsWith("a", StringComparison.OrdinalIgnoreCase)) qualitySlider.Value = QualityAuto;
                else if (int.TryParse(typed, out n)) qualitySlider.Value = Math.Max(QualityLow, Math.Min(QualityHigh, n));
                SendQuality();
                ShowQuality();
                return;
            }
            if (!qualitySlider.Enabled || qualityNames.Length == 0) return;
            string t = qualityField.Box.Text.Trim();
            int v, best = -1;
            if (t.StartsWith("a", StringComparison.OrdinalIgnoreCase)) best = qualityNames.Length - 1;
            else if (int.TryParse(t, out v))
            {
                int off = int.MaxValue;
                for (int i = 0; i < qualityNames.Length; i++)
                {
                    int q;
                    if (int.TryParse(QualityShort(QualityAt(i)), out q) && Math.Abs(q - v) < off) { best = i; off = Math.Abs(q - v); }
                }
            }
            if (best >= 0)
            {
                qualitySlider.Value = best;
                SendQuality();
            }
            ShowQuality();
        }

        int sizeSent = -1;                      // the slider position the phone has

        /// <summary>The height in a size name such as "1280 × 720  (HD)", 0 if there is none.</summary>
        static int HeightOf(string name)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"\d+\D+(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        string SizeAt(int pos) { return sizeNames[sizeNames.Length - 1 - pos]; }

        void FillSizes(string list, int index)
        {
            sizeNames = list.Length == 0 ? new string[0] : list.Split('|');
            int max = Math.Max(0, sizeNames.Length - 1);
            if (sizeSlider.Maximum != max) sizeSlider.Maximum = max;
            sizeSent = index >= 0 && index < sizeNames.Length ? sizeNames.Length - 1 - index : -1;
            int pos = Math.Max(0, sizeSent);
            if (sizeSlider.Value != pos) sizeSlider.Value = pos;
            if (!sizeField.Box.Focused) ShowSize();
        }

        void ShowSize()
        {
            string name = sizeNames.Length == 0 ? "" : SizeAt(sizeSlider.Value);
            string t = name.Length == 0 ? "" : HeightOf(name).ToString();
            if (sizeField.Box.Text != t) sizeField.Box.Text = t;
            if (zoomTip.GetToolTip(sizeSlider) != name) zoomTip.SetToolTip(sizeSlider, name);
        }

        void SendSize()
        {
            if (!sizeSlider.Enabled || sizeNames.Length == 0 || sizeSlider.Value == sizeSent) return;
            sizeSent = sizeSlider.Value;
            Touch("size");
            Queue("size", (sizeNames.Length - 1 - sizeSlider.Value).ToString());
        }

        /// <summary>A typed height becomes the nearest size the camera offers.</summary>
        void TypedSize()
        {
            int v;
            if (!sizeSlider.Enabled || sizeNames.Length == 0) return;
            if (int.TryParse(sizeField.Box.Text.Trim().TrimEnd('p', 'P'), out v))
            {
                int best = 0;
                for (int i = 1; i < sizeNames.Length; i++)
                    if (Math.Abs(HeightOf(SizeAt(i)) - v) < Math.Abs(HeightOf(SizeAt(best)) - v)) best = i;
                sizeSlider.Value = best;
                SendSize();
            }
            ShowSize();
        }

        static int RateIndex(int fps)
        {
            int best = 0;
            for (int i = 1; i < CamRates.Length; i++)
                if (Math.Abs(CamRates[i] - fps) < Math.Abs(CamRates[best] - fps)) best = i;
            return best;
        }

        /// <summary>A typed frame rate becomes the nearest one the app offers.</summary>
        void TypedCamFps()
        {
            int v;
            if (!camFps.Enabled) return;
            if (int.TryParse(camFpsField.Box.Text.Trim(), out v))
            {
                int pos = RateIndex(v);
                if (pos != camFps.Value)
                {
                    camFps.Value = pos;
                    Touch("camfps");
                    Queue("camfps", CamRates[pos].ToString());
                }
            }
            camFpsField.Box.Text = CamRates[camFps.Value].ToString();
        }

        void SendZoom()
        {
            Touch("zoom");
            ShowZoom(true);
            zoomDirty = true;
            if (!zoomTimer.Enabled) zoomTimer.Start();
        }

        /// <summary>Takes over what was typed into the zoom box: with comma or point, limited to what the camera can do.</summary>
        void TypedZoom()
        {
            if (!zoomBox.Modified) return;
            string t = zoomBox.Text.Trim().TrimEnd('x', 'X').Trim().Replace(',', '.');
            double z;
            if (!double.TryParse(t, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out z) || double.IsNaN(z))
            {
                ShowZoom(true);
                Say("Bitte beim Zoom eine Zahl eingeben, zum Beispiel 1,5.", Color.DarkRed);
                return;
            }
            zoomNow = Math.Max(zoomMin, Math.Min(zoomMax, Math.Round(z, 2)));
            PlaceZoom();
            SendZoom();
        }

        /// <summary>Moves the slider to the current value.</summary>
        void PlaceZoom()
        {
            if (zoomMax <= zoomMin) return;
            int pos = Math.Max(0, Math.Min(100, (int)Math.Round((zoomNow - zoomMin) / (zoomMax - zoomMin) * 100)));
            if (zoom.Value != pos) zoom.Value = pos;
        }

        /// <summary>force = false: what the user is typing right now stays.</summary>
        void ShowZoom(bool force)
        {
            if (!force && zoomBox.Enabled && zoomBox.Focused && zoomBox.Modified) return;
            string t = ZoomText(zoomNow);
            if (zoomBox.Text != t) zoomBox.Text = t;
            zoomBox.Modified = false;
        }

        static string ZoomText(double z)
        {
            return z.ToString("0.0#", System.Globalization.CultureInfo.CurrentCulture);
        }

        void SetInputs(bool on)
        {
            // only what really changes is touched: the phone is asked every three seconds and nothing should flicker
            foreach (Control c in inputs) if (c.Enabled != on) c.Enabled = on;
            if (!on && reboot.Enabled) reboot.Enabled = false;
            if (!on && appUpdate.Visible) appUpdate.Visible = false;
            if (nameBox.Enabled != (on && canRename)) nameBox.Enabled = on && canRename;
            if (rename.Enabled != (on && canRename)) rename.Enabled = on && canRename;
        }

        void Say(string text, Color color)
        {
            if (status.Text != text) status.Text = text;
            if (status.ForeColor != color) status.ForeColor = color;
        }

        /// <summary>The phone that is shown here (null = none selected).</summary>
        /// <summary>"App auf x.y.z aktualisieren": the window places it between "Adresse kopieren" and "Programm beenden".</summary>
        public Button UpdateButton { get { return appUpdate; } }

        public void SetCam(Cam c)
        {
            if (c == cam) return;
            cam = c;
            generation++;
            touched.Clear();
            lock (sendLock) { pending.Clear(); }
            zoomDirty = false;
            zoomTimer.Stop();
            ShowZoom(true);                          // a number typed for the other phone is dropped
            lastPoll = DateTime.MinValue;
            settleUntil = DateTime.MinValue;
            foreach (ComboBox b in new ComboBox[] { cbCamera, cbScreen }) { b.Items.Clear(); b.SelectedIndex = -1; }
            FillSizes("", -1);
            FillQualities("", -1);
            camFps.Value = 0;
            camFpsField.Box.Text = "";
            phoneName = nameBox.Text = "";
            canRename = false;
            SetInputs(false);
            if (c == null) Say("Wähle links in der Liste eine Kamera aus.", Color.Gray);
            else Say("Verbinde mit dem Handy ...", Color.DimGray);
        }

        /// <summary>Called once a second by the window: asks the phone every three seconds while the window is shown.</summary>
        public void Tick()
        {
            if (cam == null || !Active || busy || sendRunning) return;
            if ((DateTime.Now - lastPoll).TotalSeconds < 3) return;
            Poll();
        }

        void Poll()
        {
            busy = true;
            lastPoll = DateTime.Now;
            int gen = generation;
            Cam c = cam;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string answer = PhoneControl.Request(c, "GET", "/control/state");
                Post(delegate
                {
                    busy = false;
                    if (gen == generation) Apply(answer);
                });
            });
        }

        /// <summary>A change is sent at once; changes that come in while a request is on its way are sent together afterwards
        /// (the last value of each setting wins).</summary>
        void Queue(string key, string value)
        {
            if (cam == null) return;
            lock (sendLock)
            {
                pending[key] = value;
                if (sendRunning) return;
                sendRunning = true;
            }
            int gen = generation;
            ThreadPool.QueueUserWorkItem(delegate { SendLoop(gen); });
        }

        void SendLoop(int gen)
        {
            while (true)
            {
                string query;
                Cam c = cam;
                lock (sendLock)
                {
                    if (pending.Count == 0 || c == null) { pending.Clear(); sendRunning = false; return; }
                    List<string> parts = new List<string>();
                    foreach (KeyValuePair<string, string> kv in pending) parts.Add(kv.Key + "=" + kv.Value);
                    pending.Clear();
                    query = string.Join("&", parts.ToArray());
                }
                string answer = PhoneControl.Request(c, "POST", "/control/set?" + query);
                int g = gen;
                Post(delegate { SendDone(g, answer, query); });
            }
        }

        void SendDone(int gen, string answer, string query)
        {
            if (IsDisposed || gen != generation) return;
            if (answer == null)
            {
                Say("Das Handy ist nicht erreichbar. Die Änderung wurde nicht gesendet.", Color.DarkRed);
                return;
            }
            if (!answer.StartsWith("enabled=1"))
            {
                Say("Die Fernsteuerung ist am Handy ausgeschaltet.", Color.DarkOrange);
                return;
            }
            Say("Gesendet.", Color.DarkGreen);
            // look at what the phone really did: soon, after a camera change only when it has restarted
            lastPoll = query.Contains("camera=") ? DateTime.Now : DateTime.Now.AddSeconds(-2);
        }

        /// <summary>
        /// The update button is always there for a phone that can be updated from the PC. It is active when this PC holds
        /// a newer APK than the phone runs; otherwise it says why there is nothing to do.
        /// </summary>
        void ShowUpdate(bool able, string version)
        {
            if (!able)
            {
                if (appUpdate.Visible) appUpdate.Visible = false;
                return;
            }
            int code = 0;
            string apk = UpdateServer.Dir != null ? UpdateServer.Newest(out code) : null;
            Version v;
            int has = Version.TryParse(version, out v) ? v.Major * 10000 + v.Minor * 100 + Math.Max(0, v.Build) : int.MaxValue;
            string text;
            bool active = false;
            if (UpdateServer.Error != null) text = "App-Update nicht möglich (Port " + UpdateServer.Port + " belegt)";
            else if (apk == null) text = "App-Update: keine APK im Update-Ordner";
            else if (code > has)
            {
                text = "App auf " + code / 10000 + "." + code / 100 % 100 + "." + code % 100 + " aktualisieren";
                active = true;
            }
            else text = "App ist aktuell (" + version + ")";
            if (appUpdate.Text != text) appUpdate.Text = text;
            if (appUpdate.Enabled != active) appUpdate.Enabled = active;
            if (!appUpdate.Visible) appUpdate.Visible = true;
        }

        void UpdateApp()
        {
            if (cam == null) return;
            appUpdate.Enabled = false;
            Say("Sende das Update an das Handy ...", Color.DimGray);
            Cam c = cam;
            int gen = generation;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string answer = PhoneControl.Request(c, "POST", "/control/set?update=" + UpdateServer.Port);
                Post(delegate
                {
                    if (IsDisposed || gen != generation) return;
                    if (answer != null && answer.StartsWith("enabled=1"))
                    {
                        settleUntil = DateTime.Now.AddSeconds(20);
                        lastPoll = DateTime.Now.AddSeconds(17);
                        Say("Update gesendet. Falls das Handy fragt: \"Installieren\" antippen.", Color.DarkGreen);
                    }
                    else
                    {
                        Say("Das Update konnte nicht gesendet werden.", Color.DarkRed);
                        lastPoll = DateTime.MinValue;
                    }
                });
            });
        }

        void Rename()
        {
            if (cam == null || !canRename) return;
            string n = nameBox.Text.Replace('|', ' ').Trim();
            if (n.Length == 0 || n == cam.Name) return;
            Cam c = cam;
            string oldSlug = c.Slug, slug = Hub.Slug(n);
            Form owner = FindForm();
            if (slug != oldSlug)
            {
                foreach (KeyValuePair<string, Cam> kv in Hub.Snapshot())
                {
                    if (kv.Key == slug && (DateTime.Now - kv.Value.Seen).TotalSeconds < 12)
                    {
                        MessageBox.Show(owner, "So heißt schon ein anderes Handy.", "Handy umbenennen",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                if (MessageBox.Show(owner, "\"" + c.Name + "\" in \"" + n + "\" umbenennen?\n\n"
                    + "Dabei ändert sich die Adresse für OBS auf\n" + Hub.UrlFor(slug)
                    + "\n\nTrage sie danach in der Browser-Quelle neu ein.",
                    "Handy umbenennen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            Say("Sende den neuen Namen an das Handy ...", Color.DimGray);
            int gen = generation;
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (slug != oldSlug)
                {
                    // the fisheye correction goes with the phone to its new name
                    Settings.SetLens(slug, c.Lens);
                }
                string answer = PhoneControl.Request(c, "POST", "/control/set?name=" + Uri.EscapeDataString(n));
                Post(delegate
                {
                    if (IsDisposed || gen != generation) return;
                    if (answer == null || !answer.StartsWith("enabled=1"))
                    {
                        Say("Der Name konnte nicht geändert werden.", Color.DarkRed);
                        return;
                    }
                    if (slug != oldSlug)
                    {
                        Hub.Rename(oldSlug, slug, c.Lens);
                        if (Renamed != null) Renamed(slug);
                    }
                    lastPoll = DateTime.MinValue;
                });
            });
        }

        void Reboot()
        {
            if (cam == null) return;
            Form owner = FindForm();
            if (MessageBox.Show(owner, "Das Handy \"" + cam.Name + "\" jetzt neu starten?\nDas Bild fällt für etwa ein bis zwei Minuten aus.",
                "Handy neu starten", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Say("Sende den Neustart an das Handy ...", Color.DimGray);
            SetInputs(false);
            Cam c = cam;
            int gen = generation;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string answer = PhoneControl.Request(c, "POST", "/control/set?reboot=1");
                Post(delegate
                {
                    if (IsDisposed || gen != generation) return;
                    if (answer != null && answer.StartsWith("enabled=1"))
                    {
                        settleUntil = DateTime.Now.AddSeconds(120);
                        lastPoll = DateTime.Now.AddSeconds(117);
                        Say("Das Handy startet neu. Es erscheint nach ein bis zwei Minuten wieder.", Color.DarkGreen);
                    }
                    else
                    {
                        Say("Der Neustart konnte nicht gesendet werden.", Color.DarkRed);
                        lastPoll = DateTime.MinValue;
                    }
                });
            });
        }

        void Fill(ComboBox box, string list, int index)
        {
            if (box.DroppedDown) return;                 // the user is choosing right now
            string[] items = list.Length == 0 ? new string[0] : list.Split('|');
            bool same = box.Items.Count == items.Length;
            for (int i = 0; same && i < items.Length; i++) if (!string.Equals((string)box.Items[i], items[i])) same = false;
            if (!same)
            {
                box.Items.Clear();
                box.Items.AddRange(items);
            }
            FitCombos();
            int idx = index >= 0 && index < box.Items.Count ? index : -1;
            if (box.SelectedIndex != idx) box.SelectedIndex = idx;
        }

        static int IntOf(Dictionary<string, string> d, string key, int def)
        {
            string v;
            int r;
            return d.TryGetValue(key, out v) && int.TryParse(v, out r) ? r : def;
        }

        void Apply(string text)
        {
            if (IsDisposed || sendRunning) return;
            if (DateTime.Now < settleUntil) return;         // the phone is restarting its camera
            if (text == null)
            {
                Say("Das Handy ist nicht erreichbar.", Color.DarkRed);
                SetInputs(false);
                return;
            }
            Dictionary<string, string> d = PhoneControl.Parse(text);
            string v;
            if (!d.TryGetValue("enabled", out v))
            {
                Say("Dieses Handy hat eine ältere Guckerl-Version ohne Fernsteuerung. Aktualisiere die App.", Color.DarkOrange);
                SetInputs(false);
                return;
            }
            if (v != "1")
            {
                Say("Die Fernsteuerung ist am Handy ausgeschaltet. Dort im Menü \"Fernsteuerung vom PC erlauben\" einschalten.", Color.DarkOrange);
                SetInputs(false);
                return;
            }
            string who = d.ContainsKey("name") ? d["name"] : cam.Name;
            string ver = d.ContainsKey("version") ? d["version"] : "";
            string err = d.ContainsKey("error") ? d["error"] : "";
            if (err.Length > 0) Say("Handy meldet: " + err, Color.DarkOrange);
            else Say("Angezeigt wird " + who + " (App " + ver + ")", Color.DarkGreen);
            canRename = IntOf(d, "canrename", 0) == 1;
            SetInputs(true);
            if (d.ContainsKey("name"))
            {
                // what the user is typing stays
                if (nameBox.Text == phoneName && !nameBox.Focused && nameBox.Text != d["name"]) nameBox.Text = d["name"];
                phoneName = d["name"];
            }
            bool canReboot = IntOf(d, "canreboot", 0) == 1;                                            // only a kiosk phone can restart
            if (reboot.Enabled != canReboot) reboot.Enabled = canReboot;
            if (reboot.Visible != canReboot) reboot.Visible = canReboot;
            ShowUpdate(IntOf(d, "canupdate", 0) == 1, ver);
            // only what the user has not touched just now is taken over from the phone
            if (!Fresh("camera")) Fill(cbCamera, d.ContainsKey("cameras") ? d["cameras"] : "", IntOf(d, "camera", -1));
            if (!Fresh("size") && !Fresh("camera")) FillSizes(d.ContainsKey("sizes") ? d["sizes"] : "", IntOf(d, "size", -1));
            if (!Fresh("quality"))
            {
                if (d.ContainsKey("qvalue")) FillQualityValue(IntOf(d, "qvalue", 0));
                else FillQualities(d.ContainsKey("qualities") ? d["qualities"] : "", IntOf(d, "quality", -1));
            }
            if (!Fresh("screen")) Fill(cbScreen, d.ContainsKey("screens") ? d["screens"] : "", IntOf(d, "screen", -1));
            if (!Fresh("camfps"))
            {
                int fi = RateIndex(IntOf(d, "camfps", 60));
                if (camFps.Value != fi) camFps.Value = fi;
                if (!camFpsField.Box.Focused) camFpsField.Box.Text = CamRates[fi].ToString();
            }
            if (!Fresh("mute") && chkMute.Checked != (IntOf(d, "muted", 0) != 0)) chkMute.Checked = !chkMute.Checked;
            if (!Fresh("stream") && chkStream.Checked != (IntOf(d, "streaming", 1) != 0)) chkStream.Checked = !chkStream.Checked;
            double zmin = 1, zmax = 1, zcur = 1;
            System.Globalization.NumberStyles f = System.Globalization.NumberStyles.Float;
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            double.TryParse(d.ContainsKey("minzoom") ? d["minzoom"] : "1", f, inv, out zmin);
            double.TryParse(d.ContainsKey("maxzoom") ? d["maxzoom"] : "1", f, inv, out zmax);
            double.TryParse(d.ContainsKey("zoom") ? d["zoom"] : "1", f, inv, out zcur);
            if (!Fresh("zoom"))
            {
                zoomMin = zmin;
                zoomMax = Math.Max(zmax, zmin);
                bool canZoom = zoomMax > zoomMin;
                zoomNow = zcur;
                if (zoom.Enabled != canZoom) zoom.Enabled = canZoom;
                if (zoomField.Enabled != canZoom) zoomField.Enabled = canZoom;
                PlaceZoom();
                ShowZoom(false);
                string tip = "Zahl von " + ZoomText(zoomMin) + " bis " + ZoomText(zoomMax) + " eingeben und Enter drücken";
                if (zoomTip.GetToolTip(zoomBox) != tip) zoomTip.SetToolTip(zoomBox, tip);
            }
        }
    }

    /// <summary>Grid over a picture: thirds in both directions and a small cross in the middle, drawn in light with a
    /// dark shadow so that it can be seen on bright and dark pictures.</summary>
    static class GridPainter
    {
        /// <summary>The area the picture really covers inside a PictureBox in zoom mode (without the black bars).</summary>
        public static Rectangle ImageRect(PictureBox p)
        {
            Image img = p.Image;
            if (img == null || img.Width == 0 || img.Height == 0) return Rectangle.Empty;
            double r = Math.Min((double)p.ClientSize.Width / img.Width, (double)p.ClientSize.Height / img.Height);
            int w = (int)(img.Width * r), h = (int)(img.Height * r);
            return new Rectangle((p.ClientSize.Width - w) / 2, (p.ClientSize.Height - h) / 2, w, h);
        }

        /// <summary>
        /// Squares counted from the centre of the picture, dashed. Size: eight squares across the picture width, so a
        /// billiard table (1:2, 4 x 8 squares) fits exactly; where the picture's size does not fit the squares, the
        /// partial squares are at the edges. The centre lines are stronger and the centre has a ring.
        /// </summary>
        public static void Draw(Graphics g, Rectangle r)
        {
            if (r.Width < 40 || r.Height < 40) return;
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            float cell = Math.Min(r.Width / 8f, r.Height / 4f);
            if (cell < 6f) return;
            System.Drawing.Drawing2D.GraphicsState state = g.Save();
            g.SetClip(r);
            // (colour, width, strong lines only)
            for (int pass = 0; pass < 2; pass++)
            {
                bool shadow = pass == 0;
                Color col = shadow ? Color.FromArgb(130, 0, 0, 0) : Color.FromArgb(215, 255, 255, 255);
                float thin = shadow ? 3f : 1f;
                float thick = shadow ? 4f : 2f;
                for (int axis = 0; axis < 2; axis++)
                {
                    bool vertical = axis == 0;
                    float span = vertical ? r.Width : r.Height;
                    float mid = vertical ? cx : cy;
                    int n = (int)Math.Floor(span / 2f / cell + 0.001f);
                    for (int k = -n; k <= n; k++)
                    {
                        float width = k == 0 ? thick : thin;
                        using (Pen p = new Pen(col, width))
                        {
                            // a dash of 5 px and a gap of 4 px, whatever the pen width is
                            p.DashPattern = new float[] { 5f / width, 4f / width };
                            float pos = mid + k * cell;
                            if (vertical) g.DrawLine(p, pos, r.Top, pos, r.Bottom);
                            else g.DrawLine(p, r.Left, pos, r.Right, pos);
                        }
                    }
                }
                // marker in the centre: a ring
                float ring = Math.Max(7f, cell / 6f);
                using (Pen p = new Pen(col, shadow ? 4f : 2f))
                {
                    g.DrawEllipse(p, cx - ring, cy - ring, ring * 2, ring * 2);
                }
            }
            g.Restore(state);
        }
    }

    /// <summary>Horizontal line that stays level whatever the phone does (the phone sends the tilt with every picture),
    /// with the numbers below it. The line is drawn here only; the picture that goes to OBS is not changed.</summary>
    static class LevelPainter
    {
        public static void Draw(Graphics g, Rectangle r, bool hasTilt, float roll, float pitch, float x, float y)
        {
            if (r.Width < 60 || r.Height < 60) return;
            System.Drawing.Drawing2D.GraphicsState state = g.Save();
            g.SetClip(r);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            string text;
            Color color;
            if (!hasTilt)
            {
                text = "Keine Neigungsdaten: Guckerl-App am Handy aktualisieren";
                color = Color.FromArgb(255, 213, 79);
            }
            else if (!float.IsNaN(x) && !float.IsNaN(y))
            {
                float tilt = (float)Math.Sqrt(x * x + y * y);
                color = tilt <= 0.5f ? Color.FromArgb(124, 252, 0) : Color.FromArgb(255, 213, 79);
                DrawBubble(g, r, x, y, tilt, color);
                text = "Neigung " + tilt.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + "°";
            }
            else
            {
                bool level = !float.IsNaN(roll) && Math.Abs(roll) <= 0.5f;
                color = level ? Color.FromArgb(124, 252, 0) : Color.FromArgb(255, 213, 79);
                if (!float.IsNaN(roll))
                {
                    double a = roll * Math.PI / 180.0;
                    float len = r.Width + r.Height;
                    float dx = (float)Math.Cos(a) * len, dy = (float)Math.Sin(a) * len;
                    using (Pen dark = new Pen(Color.FromArgb(140, 0, 0, 0), 4f))
                    using (Pen light = new Pen(color, 2f))
                    {
                        g.DrawLine(dark, cx - dx, cy - dy, cx + dx, cy + dy);
                        g.DrawLine(light, cx - dx, cy - dy, cx + dx, cy + dy);
                    }
                }
                string p = float.IsNaN(pitch) ? "-" : pitch.ToString("0", System.Globalization.CultureInfo.CurrentCulture) + "°";
                string ro = float.IsNaN(roll) ? "-" : roll.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.CurrentCulture) + "°";
                text = "Neigung " + p + "   Verdrehung " + ro;
            }
            float size = Math.Max(9f, Math.Min(15f, r.Width / 24f));
            using (Font font = new Font("Segoe UI", size, FontStyle.Bold))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Far;
                RectangleF box = new RectangleF(r.Left, r.Top, r.Width, r.Height - 4);
                using (Brush shadow = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                {
                    foreach (PointF o in new PointF[] { new PointF(-1, 0), new PointF(1, 0), new PointF(0, -1), new PointF(0, 1) })
                        g.DrawString(text, font, shadow, new RectangleF(box.X + o.X, box.Y + o.Y, box.Width, box.Height), sf);
                }
                using (Brush b = new SolidBrush(color)) g.DrawString(text, font, b, box, sf);
            }
            g.Restore(state);
        }

        /// <summary>Circular level for a phone lying flat, like on the phone's screen: the bubble moves to the side of the
        /// picture that is higher; 5 degrees reach the rim, in the middle ring (0.5 degrees) the phone lies level.</summary>
        static void DrawBubble(Graphics g, Rectangle r, float x, float y, float tilt, Color color)
        {
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            float outer = Math.Min(r.Width, r.Height) * 0.3f, bubble = outer * 0.16f;
            const float range = 5f;
            float perDegree = (outer - bubble) / range;
            float k = tilt > range ? range / tilt : 1;          // stays at the rim when the tilt is larger
            float bx = cx + x * k * perDegree, by = cy - y * k * perDegree;
            using (Pen dark = new Pen(Color.FromArgb(140, 0, 0, 0), 4f))
            using (Pen light = new Pen(color, 2f))
            using (Brush fill = new SolidBrush(Color.FromArgb(190, color)))
            {
                foreach (float radius in new float[] { outer, bubble + 0.5f * perDegree })
                {
                    g.DrawEllipse(dark, cx - radius, cy - radius, 2 * radius, 2 * radius);
                    g.DrawEllipse(light, cx - radius, cy - radius, 2 * radius, 2 * radius);
                }
                g.FillEllipse(fill, bx - bubble, by - bubble, 2 * bubble, 2 * bubble);
                g.DrawEllipse(dark, bx - bubble, by - bubble, 2 * bubble, 2 * bubble);
            }
        }
    }

    /// <summary>Own window with the live picture of one phone: freely resizable, double click = borderless full screen.</summary>
    class ViewerForm : Form
    {
        readonly Preview pv = new Preview();
        readonly PictureBox pic = new PictureBox();
        readonly Label info = new Label();
        readonly string camName;
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        int framePending;
        int framesTotal, framesPrev;
        string cur = "";
        bool full;
        FormWindowState prevState;
        Rectangle prevBounds;

        /// <summary>Set by the main window: opens the remote control window of this phone.</summary>
        public Action OpenRemote;

        public ViewerForm(string name, string url)
        {
            camName = name;
            Text = "Guckerl – " + name;
            BackColor = Color.Black;
            ClientSize = new Size(960, 540);
            MinimumSize = new Size(320, 220);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            DoubleBuffered = true;
            Icon = MainForm.AppIcon();

            pic.Dock = DockStyle.Fill;
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.Black;
            pic.DoubleClick += delegate { ToggleFull(); };
            pic.Paint += delegate(object sender, PaintEventArgs e)
            {
                if (Hub.GridOn) GridPainter.Draw(e.Graphics, GridPainter.ImageRect(pic));
                if (Hub.LevelOn) LevelPainter.Draw(e.Graphics, GridPainter.ImageRect(pic), pv.HasTilt, pv.Roll, pv.Pitch, pv.BubbleX, pv.BubbleY);
            };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Raster ein/aus (G)", null, delegate { ToggleGrid(); });
            menu.Items.Add("Wasserwaage ein/aus (L)", null, delegate { ToggleLevel(); });
            menu.Items.Add("Vollbild ein/aus (Doppelklick, F11)", null, delegate { ToggleFull(); });
            menu.Items.Add("Handy fernsteuern (C)", null, delegate { if (OpenRemote != null) OpenRemote(); });
            pic.ContextMenuStrip = menu;
            Controls.Add(pic);

            info.AutoSize = true;
            info.ForeColor = Color.Gray;
            info.BackColor = Color.Transparent;
            info.Font = new Font("Segoe UI", 12f);
            info.Text = "Verbinde mit dem Handy ...";
            info.Parent = pic;
            pic.Resize += delegate { CenterInfo(); };
            CenterInfo();

            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape && full) { ToggleFull(); e.Handled = true; }
                else if (e.KeyCode == Keys.F11 || (e.KeyCode == Keys.Enter && e.Alt)) { ToggleFull(); e.Handled = true; }
                else if (e.KeyCode == Keys.G) { ToggleGrid(); e.Handled = true; }
                else if (e.KeyCode == Keys.L) { ToggleLevel(); e.Handled = true; }
                else if (e.KeyCode == Keys.C && OpenRemote != null) { OpenRemote(); e.Handled = true; }
            };

            pv.OnFrame = delegate
            {
                if (Interlocked.CompareExchange(ref framePending, 1, 0) == 0 && IsHandleCreated)
                {
                    try { BeginInvoke(new Action(ShowFrame)); } catch (Exception) { }
                }
            };
            tick.Interval = 1000;
            tick.Tick += delegate { Tick(); };
            tick.Start();
            SetUrl(url);
        }

        /// <summary>Called by the main window: the frame rate slider applies to all windows together. null = off (0 FPS).</summary>
        public void SetUrl(string url)
        {
            if (url == cur) return;
            cur = url;
            if (url == null)
            {
                pv.Stop();
                info.Text = "Vorschau ist aus (Bildrate 0)";
                info.Visible = true;
                CenterInfo();
            }
            else
            {
                pv.Start(url);
            }
        }

        void ToggleGrid()
        {
            Hub.GridOn = !Hub.GridOn;
            Settings.GridOn = Hub.GridOn;
            pic.Invalidate();
        }

        void ToggleLevel()
        {
            Hub.LevelOn = !Hub.LevelOn;
            Settings.LevelOn = Hub.LevelOn;
            pic.Invalidate();
        }

        public void RefreshGrid()
        {
            pic.Invalidate();
        }

        void CenterInfo()
        {
            info.Location = new Point(Math.Max(0, (pic.Width - info.Width) / 2), Math.Max(0, (pic.Height - info.Height) / 2));
        }

        void ShowFrame()
        {
            Interlocked.Exchange(ref framePending, 0);
            Bitmap b = pv.TakeFrame();
            if (b == null) return;
            Image old = pic.Image;
            pic.Image = b;
            if (old != null) old.Dispose();
            framesTotal++;
            if (info.Visible) info.Visible = false;
        }

        void Tick()
        {
            int fps = framesTotal - framesPrev;
            framesPrev = framesTotal;
            string state = pv.State;
            pic.Invalidate();           // the grid may have been switched in another window
            if (cur == null)
            {
                info.Text = "Vorschau ist aus (Bildrate 0)";
                info.Visible = true;
                CenterInfo();
            }
            else if (state != "ok")
            {
                info.Text = state == "error" ? "Keine Verbindung zum Handy – versuche es weiter ..." : "Verbinde mit dem Handy ...";
                info.Visible = true;
                CenterInfo();
            }
            PreviewStats st = pv.Stats;
            // unlimited like OBS, so the numbers show what really arrives
            Text = "Guckerl – " + camName + (state == "ok"
                ? "  ·  " + fps + " Bilder/s  ·  " + st.Mbit.ToString("0.0") + " Mbit/s  ·  längste Pause " + st.MaxGapMs + " ms" : "");
        }

        void ToggleFull()
        {
            if (!full)
            {
                prevState = WindowState;
                prevBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
                full = true;
            }
            else
            {
                full = false;
                FormBorderStyle = FormBorderStyle.Sizable;
                if (prevState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
                else Bounds = prevBounds;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            tick.Stop();
            pv.Stop();
            Image old = pic.Image;
            pic.Image = null;
            if (old != null) old.Dispose();
            base.OnFormClosed(e);
        }
    }

    class PreviewStats
    {
        public int Received;    // frames per second that arrived
        public double Mbit;     // megabit per second
        public int AvgKb;       // average frame size in KB
        public int MaxGapMs;    // longest pause between two frames within that second
    }

    /// <summary>Reads the phone's MJPEG stream as one more viewer next to OBS (frame rate set with ?fps=).</summary>
    class Preview
    {
        class Run
        {
            public volatile bool Stop;
            public HttpWebRequest Req;
        }

        readonly object sync = new object();
        Bitmap latest;
        Run run;
        public volatile string State = "off";
        public volatile PreviewStats Stats = new PreviewStats();
        public volatile int LastFrameTick;
        public Action OnFrame;
        public volatile float Roll = float.NaN;         // horizon against the picture's horizontal, degrees (NaN: unknown)
        public volatile float Pitch = float.NaN;        // degrees the camera looks down
        public volatile float BubbleX = float.NaN, BubbleY = float.NaN;   // only while the phone lies flat
        public volatile bool HasTilt;                   // the phone sends tilt data at all

        /// <summary>Takes over the tilt that the phone writes into every picture, see FrameTilt.</summary>
        void ReadTilt(byte[] jpg)
        {
            float roll, pitch, x, y;
            bool has = FrameTilt.Read(jpg, out roll, out pitch, out x, out y);
            Roll = roll;
            Pitch = pitch;
            BubbleX = x;
            BubbleY = y;
            HasTilt = has;
        }

        public Bitmap TakeFrame()
        {
            lock (sync)
            {
                Bitmap b = latest;
                latest = null;
                return b;
            }
        }

        public void Start(string url)
        {
            Stop();
            Run r = new Run();
            run = r;
            State = "connecting";
            Stats = new PreviewStats();
            LastFrameTick = Environment.TickCount;
            Thread t = new Thread(delegate() { Loop(url, r); });
            t.IsBackground = true;
            t.Start();
        }

        public void Stop()
        {
            Run r = run;
            run = null;
            if (r != null)
            {
                r.Stop = true;
                try { if (r.Req != null) r.Req.Abort(); } catch (Exception) { }
            }
            State = "off";
            Stats = new PreviewStats();
            lock (sync)
            {
                if (latest != null) { latest.Dispose(); latest = null; }
            }
        }

        void SetState(Run r, string state)
        {
            if (run == r) State = state;
        }

        void Loop(string url, Run r)
        {
            while (!r.Stop)
            {
                try
                {
                    SetState(r, "connecting");
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Proxy = null;
                    req.KeepAlive = false;
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 10000;
                    req.Headers["X-Guckerl-Preview"] = "1";
                    r.Req = req;
                    using (WebResponse resp = req.GetResponse())
                    using (Stream raw = resp.GetResponseStream())
                    using (BufferedStream s = new BufferedStream(raw, 65536))
                    {
                        SetState(r, "ok");
                        ReadFrames(s, r);
                    }
                }
                catch (Exception)
                {
                }
                if (r.Stop) return;
                SetState(r, "error");
                for (int i = 0; i < 20 && !r.Stop; i++) Thread.Sleep(100);
            }
        }

        static string ReadLine(Stream s)
        {
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                if (b == 10) break;
                if (b != 13) sb.Append((char)b);
                if (sb.Length > 2000) return null;
            }
            return sb.ToString();
        }

        void ReadFrames(Stream s, Run r)
        {
            int frames = 0;
            long bytes = 0;
            int maxGap = 0;
            int prevTick = Environment.TickCount;
            DateTime since = DateTime.Now;
            while (!r.Stop)
            {
                int len = -1;
                while (true)
                {
                    string line = ReadLine(s);
                    if (line == null) return;
                    if (line.Length == 0)
                    {
                        if (len >= 0) break;
                        continue;
                    }
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(line.Substring(15).Trim(), out len);
                }
                if (len <= 0 || len > 8000000) return;
                byte[] buf = new byte[len];
                int off = 0;
                while (off < len)
                {
                    int n = s.Read(buf, off, len - off);
                    if (n <= 0) return;
                    off += n;
                }

                int now = Environment.TickCount;
                if (frames > 0 && now - prevTick > maxGap) maxGap = now - prevTick;
                prevTick = now;
                LastFrameTick = now;
                bytes += len;
                frames++;
                ReadTilt(buf);

                // decode only when the window has taken the previous picture: otherwise the PC is the bottleneck
                bool decode;
                lock (sync) { decode = run == r && latest == null; }
                if (decode)
                {
                    Bitmap bmp = null;
                    try
                    {
                        using (MemoryStream ms = new MemoryStream(buf))
                        using (Image img = Image.FromStream(ms))
                        {
                            bmp = new Bitmap(img);
                        }
                    }
                    catch (Exception) { }
                    if (bmp != null)
                    {
                        bool stored = false;
                        lock (sync)
                        {
                            if (run == r && latest == null) { latest = bmp; stored = true; }
                        }
                        if (!stored) bmp.Dispose();
                        else
                        {
                            Action cb = OnFrame;
                            if (cb != null) cb();
                        }
                    }
                }

                double secs = (DateTime.Now - since).TotalSeconds;
                if (secs >= 1.0)
                {
                    if (run == r)
                    {
                        PreviewStats st = new PreviewStats();
                        st.Received = (int)Math.Round(frames / secs);
                        st.Mbit = bytes * 8.0 / secs / 1000000.0;
                        st.AvgKb = frames > 0 ? (int)(bytes / frames / 1024) : 0;
                        st.MaxGapMs = maxGap;
                        Stats = st;
                    }
                    frames = 0;
                    bytes = 0;
                    maxGap = 0;
                    since = DateTime.Now;
                }
            }
        }
    }

    static class Settings
    {
        const string AppKey = @"Software\GuckerlHelper";

        /// <summary>true (option --volatile): nothing is read from or written to the registry; used for tests.</summary>
        public static bool Volatile;
        static readonly Dictionary<string, int> mem = new Dictionary<string, int>();

        static int GetInt(string name, int def)
        {
            if (Volatile)
            {
                int v;
                return mem.TryGetValue(name, out v) ? v : def;
            }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppKey))
                {
                    if (k != null && k.GetValue(name) != null) return Convert.ToInt32(k.GetValue(name));
                }
            }
            catch (Exception) { }
            return def;
        }

        static void SetInt(string name, int value)
        {
            if (Volatile) { mem[name] = value; return; }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppKey))
                    k.SetValue(name, value);
            }
            catch (Exception) { }
        }

        /// <summary>Fisheye correction per camera (0 = off .. 100), by the camera's address name.</summary>
        public static int Lens(string slug)
        {
            return Math.Max(0, Math.Min(100, GetInt("Lens_" + slug, 0)));
        }

        public static void SetLens(string slug, int value)
        {
            SetInt("Lens_" + slug, Math.Max(0, Math.Min(100, value)));
        }

        /// <summary>Is the setup guide at the top hidden? -1 = not decided yet (hidden by itself once the setup is done).</summary>
        public static int StepsHidden
        {
            get { return GetInt("StepsHidden", -1); }
            set { SetInt("StepsHidden", value); }
        }

        /// <summary>What happens when the program is started while it already runs:
        /// 0 = only one (a notice), 1 = several at once, 2 = close the running ones and start the new one.</summary>
        public static int StartMode
        {
            get { return Math.Max(0, Math.Min(2, GetInt("StartMode", 0))); }
            set { SetInt("StartMode", value); }
        }

        public static int PreviewFps
        {
            get { return GetInt("PreviewFps", 15); }
            set { SetInt("PreviewFps", value); }
        }

        /// <summary>The common delay of all cameras in milliseconds (0 = no synchronisation).</summary>
        public static int SyncMs
        {
            get { return Hub.ClampSync(GetInt("SyncMs", 1500)); }
            set { SetInt("SyncMs", value); }
        }

        /// <summary>Are the settings at the right of the main window folded away?</summary>
        public static bool SettingsFolded
        {
            get { return GetInt("SettingsFolded", 0) != 0; }
            set { SetInt("SettingsFolded", value ? 1 : 0); }
        }

        /// <summary>Horizontal line (spirit level) over the preview.</summary>
        public static bool LevelOn
        {
            get { return GetInt("LevelOn", 0) != 0; }
            set { SetInt("LevelOn", value ? 1 : 0); }
        }

        /// <summary>Grid over the preview (to align the phone).</summary>
        public static bool GridOn
        {
            get { return GetInt("GridOn", 0) != 0; }
            set { SetInt("GridOn", value ? 1 : 0); }
        }
    }

    class MainForm : Form
    {
        ListView list = new ListView();
        Label banner = new Label();
        Label[] badges = new Label[4];
        Label[] texts = new Label[4];
        Label listTitle = new Label();
        Label warn = new Label();
        Button copy = new Button();
        Button quit = new Button();
        CheckBox auto = new CheckBox();
        ComboBox startModeBox = new ComboBox();
        Preview pv = new Preview();
        PictureBox pic = new PictureBox();
        Label previewTitle = new Label();
        Label previewStatus = new Label();
        Label previewNote = new Label();
        Label previewStats = new Label();
        Label previewHint = new Label();
        Label smoothNote = new Label();
        TrackBar smoothSlider = new TrackBar();
        readonly FluentField smoothField = new FluentField("", "0000");
        TextBox smoothBox { get { return smoothField.Box; } }
        TrackBar fpsSlider = new TrackBar();
        readonly FluentField fpsField = new FluentField("", "0000");
        TextBox fpsBox { get { return fpsField.Box; } }
        System.Windows.Forms.Timer fpsDebounce = new System.Windows.Forms.Timer();
        int fpsValue = 15;          // 0 = no stream, 1..60 = frames per second, 61 = unlimited
        int framePending;
        int shownTotal, shownPrev, shownFps;
        DateTime shownTime = DateTime.Now;
        string previewUrl;
        Cam previewCam;
        CheckBox autoSwitch = new CheckBox();
        IconButton maxBtn = new IconButton();
        readonly Panel side = new BufferedPanel();      // the settings on the right, one page
        PhonePanel phone = new PhonePanel();
        string wantSelect;                  // select this phone as soon as it appears (after renaming it)
        readonly FoldBar foldBar = new FoldBar();
        bool settingsFolded = Settings.SettingsFolded;
        TrackBar lensSlider = new TrackBar();
        readonly FluentField lensField = new FluentField("", "0000");
        TextBox lensBox { get { return lensField.Box; } }
        Button firewallBtn = new Button();
        Cam lensCam;
        const int SideMin = 200;
        readonly TabControl topTabs = new TabControl();     // above the list: preview and setup guide
        TabPage pagePrev, pageGuide;
        CheckBox gridCheck = new CheckBox();
        CheckBox levelCheck = new CheckBox();
        ToolTip tips = new ToolTip();
        readonly Dictionary<string, ViewerForm> viewers = new Dictionary<string, ViewerForm>();
        readonly Dictionary<string, Cam> viewerCams = new Dictionary<string, Cam>();
        int baseClientW = -1;
        int lastAutoH = -1;
        bool inLayout;
        const int ListMinH = 120;      // header and four phones
        bool versionMismatch;
        string mismatchNames = "";
        Panel notice = new BufferedPanel();
        bool noticeShown;
        Label noticeTitle = new Label();
        Label noticeText = new Label();
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        NotifyIcon tray = new NotifyIcon();
        bool reallyExit;
        readonly DateTime startedAt = DateTime.Now;
        bool fwAsked, fwChecking;
        bool startHidden;
        bool firstShow = true;
        bool copiedOnce;
        DateTime copiedAt = DateTime.MinValue;

        static readonly string[] StepText = new string[]
        {
            "Schritt 1:  Öffne die Guckerl-App auf dem Handy (Handy und PC im selben WLAN oder per USB-Kabel verbunden). "
                + "Tippe auf das Menü-Symbol (≡) und gib der Kamera einen Namen, zum Beispiel \"Küche\". "
                + "Sobald die App offen ist, erscheint die Kamera unten in der Liste und rechts das Livebild.",
            "Schritt 2:  Wähle unten in der Liste deine Kamera aus und klicke auf \"Adresse kopieren\".",
            "Schritt 3:  Öffne OBS. Klicke bei \"Quellen\" auf das Plus (+) und wähle \"Browser\". "
                + "Füge die Adresse in das Feld \"URL\" ein (Strg + V), trage Breite 1280 und Höhe 720 ein und bestätige mit OK.",
            "Schritt 4:  Fertig! Die Adresse bleibt immer gleich, auch wenn das Handy eine neue IP bekommt. "
                + "Für weitere Handys wiederholst du die Schritte 1 bis 3. Schalte unten den Autostart ein, "
                + "dann musst du nie wieder an dieses Programm denken."
        };

        public MainForm(bool startHidden)
        {
            this.startHidden = startHidden;
            Text = "Guckerl Helper " + (Hub.VersionFits("0.0") == 0 ? "(Entwicklung)" : Hub.HelperVersion);
            ClientSize = new Size(1050, 580);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10f);

            banner.Text = "EINMALIGE EINRICHTUNG – nur beim ersten Mal";
            banner.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            banner.ForeColor = Color.DarkGreen;
            banner.SetBounds(14, 10, 772, 30);
            Controls.Add(banner);

            for (int i = 0; i < 4; i++)
            {
                int y = 50 + i * 62;
                badges[i] = new Label();
                badges[i].TextAlign = ContentAlignment.MiddleCenter;
                badges[i].Font = new Font("Segoe UI", 10f, FontStyle.Bold);
                badges[i].ForeColor = Color.White;
                badges[i].SetBounds(14, y + 4, 38, 28);
                texts[i] = new Label();
                texts[i].Text = StepText[i];
                texts[i].SetBounds(62, y, 724, 58);
                Controls.Add(badges[i]);
                Controls.Add(texts[i]);
            }

            listTitle.Text = "Gefundene Kameras";
            listTitle.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            listTitle.SetBounds(14, 304, 400, 22);
            Controls.Add(listTitle);

            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.Columns.Add("Kamera", 110);
            list.Columns.Add("Akku", 80, HorizontalAlignment.Right);
            list.Columns.Add("Verbindung", 215);
            list.Columns.Add("Adresse für OBS", 245);
            list.Columns.Add("App", 65);
            list.SetBounds(14, 328, 772, 140);
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(list, true, null);
            list.DoubleClick += delegate { CopySelected(); };
            ContextMenuStrip listMenu = new ContextMenuStrip();
            listMenu.Items.Add("Vorschau in eigenem Fenster öffnen", null, delegate { OpenSelectedViewer(); });
            list.ContextMenuStrip = listMenu;
            Controls.Add(list);

            copy.Text = "Adresse kopieren";
            copy.SetBounds(14, 480, 184, 40);
            copy.Click += delegate { CopySelected(); };
            Controls.Add(copy);

            auto.Text = "Beim Windows-Start automatisch starten";
            auto.AutoSize = true;
            auto.Location = new Point(814, 508);
            auto.Checked = Autostart.IsOn();
            auto.CheckedChanged += delegate { Autostart.Set(auto.Checked); };
            Controls.Add(auto);

            quit.Text = "Programm beenden";
            quit.SetBounds(602, 480, 184, 40);
            quit.Click += delegate { ExitApp(); };
            Controls.Add(quit);

            // the phone's update button, filled and switched by the Handy tab, lives in this row
            phone.UpdateButton.SetBounds(210, 480, 380, 40);
            Controls.Add(phone.UpdateButton);

            autoSwitch.Text = "Automatisch zwischen USB und WLAN umschalten";
            autoSwitch.AutoSize = false;
            autoSwitch.Checked = !Hub.DirectMode;
            autoSwitch.SetBounds(814, 464, 300, 40);
            autoSwitch.CheckedChanged += delegate
            {
                Hub.DirectMode = !autoSwitch.Checked;
            };
            Controls.Add(autoSwitch);

            previewTitle.Text = "Vorschau";
            previewTitle.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            previewTitle.SetBounds(814, 10, 300, 22);
            Controls.Add(previewTitle);

            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.Black;
            pic.SetBounds(814, 36, 300, 169);
            // opened after the double click is over; otherwise the main window takes the focus back at once
            pic.DoubleClick += delegate { BeginInvoke(new Action(OpenSelectedViewer)); };
            pic.Paint += delegate(object sender, PaintEventArgs e)
            {
                if (Hub.GridOn) GridPainter.Draw(e.Graphics, GridPainter.ImageRect(pic));
                if (Hub.LevelOn) LevelPainter.Draw(e.Graphics, GridPainter.ImageRect(pic), pv.HasTilt, pv.Roll, pv.Pitch, pv.BubbleX, pv.BubbleY);
            };
            Controls.Add(pic);

            maxBtn.SetBounds(1082, 234, 32, 28);
            maxBtn.SetIcon("\uE740", "\u26F6");         // Full screen
            maxBtn.Click += delegate { OpenSelectedViewer(); };
            tips.SetToolTip(maxBtn, "Vorschau in eigenem, großem Fenster öffnen");
            tips.SetToolTip(pic, "Doppelklick: Vorschau in eigenem, großem Fenster öffnen");
            Controls.Add(maxBtn);

            previewStatus.SetBounds(814, 210, 300, 22);
            Controls.Add(previewStatus);

            previewStats.Font = new Font("Consolas", 9f);
            previewStats.SetBounds(814, 234, 300, 88);
            Controls.Add(previewStats);

            previewHint.Font = new Font("Segoe UI", 9f);
            previewHint.ForeColor = Color.DarkOrange;
            previewHint.SetBounds(814, 322, 300, 20);
            Controls.Add(previewHint);


            fpsSlider.Minimum = 0;
            fpsSlider.Maximum = 61;
            fpsSlider.AutoSize = false;               // otherwise Windows makes it taller with larger scaling and it covers the text below
            fpsSlider.TickStyle = TickStyle.None;     // without ticks the line is exactly in the middle of the control
            fpsSlider.SmallChange = 1;
            fpsSlider.LargeChange = 5;
            fpsSlider.SetBounds(808, 348, 306, 30);
            fpsSlider.Scroll += delegate { SetFps(fpsSlider.Value); };
            Controls.Add(fpsSlider);

            fpsBox.TextChanged += delegate
            {
                int v;
                if (TryParseFps(fpsBox.Text, out v) && v != fpsValue) SetFps(v);
            };
            fpsBox.Leave += delegate { fpsBox.Text = FpsText(fpsValue); };
            fpsBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { fpsBox.Text = FpsText(fpsValue); e.SuppressKeyPress = true; }
            };


            gridCheck.Text = "Raster";
            gridCheck.AutoSize = false;
            gridCheck.Checked = Hub.GridOn;
            gridCheck.SetBounds(814, 456, 300, 24);
            gridCheck.CheckedChanged += delegate
            {
                Hub.GridOn = gridCheck.Checked;
                Settings.GridOn = Hub.GridOn;
                pic.Invalidate();
                foreach (ViewerForm v in new List<ViewerForm>(viewers.Values)) v.RefreshGrid();
            };
            Controls.Add(gridCheck);
            levelCheck.Text = "Wasserwaage";
            levelCheck.AutoSize = false;
            levelCheck.Checked = Hub.LevelOn;
            levelCheck.SetBounds(814, 480, 300, 24);
            levelCheck.CheckedChanged += delegate
            {
                Hub.LevelOn = levelCheck.Checked;
                Settings.LevelOn = Hub.LevelOn;
                pic.Invalidate();
            };
            Controls.Add(levelCheck);
            tips.SetToolTip(levelCheck, "Eine Linie, die immer waagerecht bleibt, wie die Wasserwaage im Handy sie sieht, dazu Neigung und Verdrehung als Zahl. Gilt für dieses Programm und alle Handys; nicht im Strom für OBS.");
            tips.SetToolTip(gridCheck, "Quadrate vom Mittelpunkt aus, gestrichelt. Acht Quadrate über die Bildbreite: ein Billardtisch (1:2) passt als 4 x 8 Quadrate hinein.");

            previewNote.ForeColor = Color.DimGray;
            previewNote.Text = "Nur die Vorschau wird langsamer. OBS bekommt weiterhin das volle Bild.";
            previewNote.Font = new Font("Segoe UI", 9f);
            previewNote.SetBounds(814, 382, 300, 50);
            Controls.Add(previewNote);

            // synchronisation: the common delay of all cameras; slider 0..100 = 0 (off) to 10000 ms in steps of 100
            smoothSlider.Minimum = 0;
            smoothSlider.Maximum = 100;
            smoothSlider.AutoSize = false;
            smoothSlider.TickStyle = TickStyle.None;
            smoothSlider.SmallChange = 1;
            smoothSlider.LargeChange = 10;
            smoothSlider.SetBounds(808, 466, 306, 30);
            smoothSlider.Scroll += delegate { SetSync(smoothSlider.Value * 100); };
            Controls.Add(smoothSlider);
            // taken over on Enter or when the field is left: while typing "2000", "2" must not count
            smoothBox.Leave += delegate { TakeSyncBox(); };
            smoothBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { TakeSyncBox(); e.SuppressKeyPress = true; }
            };
            smoothNote.ForeColor = Color.DimGray;
            smoothNote.Font = new Font("Segoe UI", 9f);
            smoothNote.Text = "Bild und Ton aller Kameras erscheinen genau so lange nach der Aufnahme. 0 = aus.";
            smoothNote.SetBounds(814, 500, 300, 40);
            Controls.Add(smoothNote);
            tips.SetToolTip(smoothSlider, "Größer = verträgt längere Pausen im Netz. Wirkt nur mit der automatischen USB/WLAN-Umschaltung.");
            ApplySmoothToControls();

            fpsDebounce.Interval = 400;
            fpsDebounce.Tick += delegate
            {
                fpsDebounce.Stop();
                Settings.PreviewFps = fpsValue;
                UpdatePreview();
            };
            pv.OnFrame = delegate
            {
                if (Interlocked.CompareExchange(ref framePending, 1, 0) == 0 && IsHandleCreated)
                {
                    try { BeginInvoke(new Action(ShowFrame)); } catch (Exception) { }
                }
            };
            fpsValue = Math.Max(0, Math.Min(61, Settings.PreviewFps));
            ApplyFpsToControls();

            warn.ForeColor = Color.DarkRed;
            warn.SetBounds(14, 528, 772, 40);
            Controls.Add(warn);

            notice.BackColor = Color.FromArgb(255, 238, 238);
            notice.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen red = new Pen(Color.FromArgb(200, 0, 0), 3f))
                    e.Graphics.DrawRectangle(red, 1, 1, notice.Width - 3, notice.Height - 3);
            };
            notice.SetBounds(14, 528, 772, 67);
            noticeTitle.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            noticeTitle.ForeColor = Color.FromArgb(200, 0, 0);
            noticeTitle.BackColor = Color.Transparent;
            noticeTitle.SetBounds(12, 4, 748, 24);
            noticeText.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            noticeText.ForeColor = Color.FromArgb(200, 0, 0);
            noticeText.BackColor = Color.Transparent;
            noticeText.SetBounds(12, 28, 748, 36);
            notice.Controls.Add(noticeTitle);
            notice.Controls.Add(noticeText);
            notice.Visible = false;
            Controls.Add(notice);

            BuildTabs();

            foldBar.Click += delegate { ToggleSettings(); };
            Controls.Add(foldBar);
            ApplyFold();
            if (settingsFolded) ClientSize = new Size(ClientSize.Width - RightMin - Gap, ClientSize.Height);

            // top left: preview and setup guide behind tabs, the list of phones below
            previewTitle.Visible = false;
            banner.Visible = false;
            topTabs.Font = new Font("Segoe UI", 10f);
            pagePrev = new TabPage("Vorschau");
            pagePrev.UseVisualStyleBackColor = true;
            pagePrev.Padding = new Padding(0);
            pageGuide = new TabPage("Anleitung");
            pageGuide.UseVisualStyleBackColor = true;
            topTabs.TabPages.Add(pagePrev);
            topTabs.TabPages.Add(pageGuide);
            pagePrev.Controls.Add(pic);
            for (int i = 0; i < 4; i++)
            {
                pageGuide.Controls.Add(badges[i]);
                pageGuide.Controls.Add(texts[i]);
            }
            topTabs.SelectedIndex = Settings.StepsHidden == 1 ? 0 : 1;      // the guide first, until the setup is done
            Controls.Add(topTabs);
            tray.Icon = AppIcon();
            this.Icon = tray.Icon;
            tray.Text = "Guckerl Helper";
            tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Öffnen", null, delegate { ShowWindow(); });
            menu.Items.Add("Handy als Kiosk einrichten …", null, delegate { OpenKioskSetup(); });
            menu.Items.Add("Update-Ordner für Handys öffnen", null, delegate
            {
                try { Process.Start("explorer.exe", "\"" + UpdateServer.Dir + "\""); } catch (Exception) { }
            });
            menu.Items.Add("Firewall prüfen und freigeben …", null, delegate { ShowWindow(); CheckFirewall(false); });
            menu.Items.Add("Beenden", null, delegate { ExitApp(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowWindow(); };

            Shown += delegate { AskAutostart(); };
            Resize += delegate { DoLayout(); };

            timer.Interval = 1000;
            timer.Tick += delegate { Refresh_(); };
            timer.Start();
            Refresh_();
        }

        internal static System.Drawing.Icon AppIcon()
        {
            try
            {
                System.Drawing.Icon i = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (i != null) return i;
            }
            catch (Exception) { }
            return SystemIcons.Application;
        }

        // ---------- the settings on the right ----------

        /// <summary>A slider that takes the width and a value next to it.</summary>
        internal static Control Pair(Control fill, Control right)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.RowCount = 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.AutoSize = true;
            t.Margin = new Padding(0);
            fill.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            fill.Margin = new Padding(3, 5, 3, 3);       // the knob of a slider sits high in its control
            right.Anchor = AnchorStyles.Left;
            t.Controls.Add(fill, 0, 0);
            t.Controls.Add(right, 1, 0);
            return t;
        }

        static FlowLayoutPanel Inline(params Control[] cs)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true;
            f.WrapContents = false;
            f.FlowDirection = FlowDirection.LeftToRight;
            f.Margin = new Padding(0);
            f.Controls.AddRange(cs);
            return f;
        }

        static void StyleButton(Button b)
        {
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(10, 3, 10, 3);
        }

        static void Wrap(Control c)
        {
            c.AutoSize = true;
            c.MaximumSize = new Size(370, 0);
        }

        void BuildTabs()
        {
            side.Font = new Font("Segoe UI", 10f);
            side.AutoScroll = true;
            side.SetBounds(814, 300, 400, SideMin);
            Controls.Add(side);

            // the phone's settings (sent at once), below them those of this program; the explanations are tool tips
            phone.Renamed = delegate(string slug) { wantSelect = slug; };
            phone.Post = delegate(Action a) { try { BeginInvoke(a); } catch (Exception) { } };
            side.Controls.Add(phone);

            foreach (TrackBar t in new TrackBar[] { lensSlider, fpsSlider, smoothSlider })
            {
                t.AutoSize = false;
                t.TickStyle = TickStyle.None;
                t.Height = 26;
            }
            lensSlider.Minimum = 0;
            lensSlider.Maximum = 100;
            lensSlider.SmallChange = 1;
            lensSlider.LargeChange = 10;
            lensSlider.Enabled = false;
            lensSlider.Scroll += delegate
            {
                Cam c = SelectedCam();
                if (c == null) return;
                c.Lens = lensSlider.Value;
                Settings.SetLens(c.Slug, c.Lens);
                ShowLens();
            };
            lensBox.Leave += delegate { TakeLensBox(); };
            lensBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { TakeLensBox(); e.SuppressKeyPress = true; }
            };
            lensField.Enabled = false;
            ShowLens();
            phone.AddExtra("Fischauge %", Pair(lensSlider, lensField));
            tips.SetToolTip(lensSlider, "Fischauge ausgleichen: biegt die tonnenförmige Verzerrung einer Weitwinkelkamera gerade (gewählte "
                + "Kamera), im Bild für OBS und in der Vorschau. 0 = aus, bei leichter Verzerrung meist 20 bis 40 %. Die Ecken werden dabei "
                + "ein wenig abgeschnitten. Wirkt nur mit der automatischen USB/WLAN-Umschaltung.");

            phone.AddExtra("Vorschau-FPS", Pair(fpsSlider, fpsField));
            Controls.Remove(previewNote);           // its text is the tool tip now
            tips.SetToolTip(fpsSlider, previewNote.Text);
            tips.SetToolTip(fpsBox, previewNote.Text);

            phone.AddExtra("Puffer (s)", Pair(smoothSlider, smoothField));
            Controls.Remove(smoothNote);
            tips.SetToolTip(smoothSlider, smoothNote.Text + " " + tips.GetToolTip(smoothSlider));
            tips.SetToolTip(smoothBox, smoothNote.Text);

            tips.SetToolTip(gridCheck, tips.GetToolTip(gridCheck) + " Nur im Hilfsprogramm, nicht im Bild für OBS.");
            phone.AddChecks(gridCheck, levelCheck);

            autoSwitch.Text = "USB/WLAN auto";
            auto.Text = "Autostart";
            phone.AddChecks(autoSwitch, auto);
            tips.SetToolTip(autoSwitch, "Automatisch zwischen USB und WLAN umschalten. Nur damit läuft alles über dieses Programm; "
                + "bei eingestelltem Puffer immer an.");
            tips.SetToolTip(auto, "Beim Windows-Start automatisch starten");

            startModeBox.Items.AddRange(new object[] {
                "Nur eine Instanz (Hinweis)",
                "Mehrere erlauben",
                "Offene beenden" });
            startModeBox.SelectedIndex = Settings.StartMode;
            startModeBox.SelectedIndexChanged += delegate
            {
                if (startModeBox.SelectedIndex >= 0) Settings.StartMode = startModeBox.SelectedIndex;
            };
            phone.AddExtra("Instanzen", startModeBox);
            phone.FitCombos();
            tips.SetToolTip(startModeBox, "Wenn Guckerl Helper schon läuft (gilt beim nächsten Start). Mehrere Instanzen: Nur die zuerst "
                + "gestartete bedient die OBS-Adressen (Port " + Hub.HttpPort + "), die weiteren zeigen Vorschau und Einstellungen.");
            firewallBtn.Text = "Firewall prüfen …";
            StyleButton(firewallBtn);
            StyleButton(phone.RebootButton);
            firewallBtn.Click += delegate { CheckFirewall(false); };
            phone.AddButtons(firewallBtn, phone.RebootButton);
            tips.SetToolTip(firewallBtn, "Firewall prüfen und freigeben, falls die Handys das Programm nicht finden");
            phone.GroupRows();
        }

        void ShowLens()
        {
            lensBox.Text = lensSlider.Value.ToString();
        }

        /// <summary>Takes over what was typed into the fisheye field (0 to 100).</summary>
        void TakeLensBox()
        {
            int v;
            Cam c = lensCam;
            if (c != null && int.TryParse(lensBox.Text.Trim(), out v))
            {
                v = Math.Max(0, Math.Min(100, v));
                if (v != lensSlider.Value)
                {
                    lensSlider.Value = v;
                    c.Lens = v;
                    Settings.SetLens(c.Slug, c.Lens);
                }
            }
            ShowLens();
        }

        /// <summary>Once a second: the tabs follow the phone that is selected in the list.</summary>
        void SyncTabs()
        {
            Cam sc = SelectedCam();
            if (sc != lensCam)
            {
                lensCam = sc;
                lensSlider.Enabled = lensField.Enabled = sc != null;
                lensSlider.Value = sc != null ? sc.Lens : 0;
                ShowLens();
            }
            phone.SetCam(sc);
            phone.Active = Visible && WindowState != FormWindowState.Minimized;   // also for the update button below the list
            phone.Tick();
        }

        Cam SelectedCam()
        {
            Cam cam = null;
            if (list.SelectedItems.Count > 0)
            {
                string key = list.SelectedItems[0].Tag as string;
                lock (Hub.Cams)
                {
                    if (key != null) Hub.Cams.TryGetValue(key, out cam);
                }
            }
            return cam;
        }

        void OpenSelectedViewer()
        {
            Cam cam = SelectedCam();
            if (cam == null)
            {
                // only one phone around: take it
                lock (Hub.Cams)
                {
                    if (Hub.Cams.Count == 1)
                        foreach (Cam c in Hub.Cams.Values) cam = c;
                }
            }
            if (cam == null)
            {
                MessageBox.Show(this, "Wähle zuerst links in der Liste eine Kamera aus.", "Vorschau",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            OpenViewer(cam);
        }

        /// <summary>Shows the settings of a phone: selects it in the list and opens the tab "Handy".</summary>
        void ShowPhoneTab(Cam cam)
        {
            ShowWindow();
            if (settingsFolded) ToggleSettings();
            for (int i = 0; i < list.Items.Count; i++)
                if ((string)list.Items[i].Tag == cam.Slug) list.Items[i].Selected = true;
        }

        void OpenViewer(Cam cam)
        {
            string key = cam.Slug;
            ViewerForm v;
            if (viewers.TryGetValue(key, out v) && !v.IsDisposed)
            {
                if (v.WindowState == FormWindowState.Minimized) v.WindowState = FormWindowState.Normal;
                v.Activate();
                return;
            }
            v = new ViewerForm(cam.Name, ViewerUrl(cam));
            v.OpenRemote = delegate { ShowPhoneTab(cam); };
            viewers[key] = v;
            viewerCams[key] = cam;
            v.FormClosed += delegate { viewers.Remove(key); viewerCams.Remove(key); };
            v.Show();
            v.Activate();
        }

        /// <summary>The stream address for a viewer window; the slider of the main window limits all windows together
        /// (max = no limit, 0 = off).</summary>
        string ViewerUrl(Cam cam)
        {
            if (fpsValue <= 0) return null;
            string q = fpsValue <= 60 ? "?fps=" + fpsValue : "";
            return Hub.DirectMode
                ? "http://" + cam.Ip + ":" + cam.Port + "/video" + q
                : "http://localhost:" + Hub.HttpPort + "/" + cam.Slug + "/video" + q;
        }

        void UpdateViewers()
        {
            foreach (KeyValuePair<string, ViewerForm> kv in viewers)
            {
                Cam c;
                if (viewerCams.TryGetValue(kv.Key, out c)) kv.Value.SetUrl(ViewerUrl(c));
            }
        }

        /// <summary>Everything depends on the window size: the right side (picture) and the camera list take the extra
        /// room, the window never gets smaller than its content needs.</summary>
        /// <summary>The columns are measured from sample texts (right for every Windows scaling); the address gets the rest,
        /// so the list needs no horizontal scroll bar.</summary>
        void FitColumns()
        {
            string[] widest = { "Schrägsicht 2", "!!!  100 %", "WLAN 192.168.1.188", null, "00.00.0" };
            int rest = list.ClientSize.Width - 2;
            for (int i = 0; i < widest.Length; i++)
            {
                if (widest[i] == null) continue;
                int w = TextRenderer.MeasureText(widest[i], list.Font).Width + 2;
                if (list.Columns[i].Width != w) list.Columns[i].Width = w;
                rest -= w;
            }
            if (rest > 50 && list.Columns[3].Width != rest) list.Columns[3].Width = rest;
        }

        const int LeftMin = 560, RightMin = 400, Gap = 14;

        void DoLayout()
        {
            if (inLayout || WindowState == FormWindowState.Minimized || ClientSize.Width <= 0) return;
            inLayout = true;
            try
            {
                // extra width goes to the preview; with the settings folded away only the divider stands right of it
                int leftW = Math.Max(LeftMin, ClientSize.Width - (settingsFolded ? 2 * Gap : 3 * Gap + RightMin));
                int rx = Gap + leftW + Gap;
                int rw = Math.Max(RightMin, ClientSize.Width - rx - Gap);

                // left: tabs with preview / guide, list below
                topTabs.SetBounds(Gap, 10, leftW, topTabs.Height);
                int pw = topTabs.DisplayRectangle.Width;
                int picH = pw * 9 / 16;                 // the phone's view is always 16:9, so no black bars at the sides
                // unless the window is so wide that the list below would not fit on the screen any more
                int screenH = WindowState == FormWindowState.Maximized ? ClientSize.Height
                    : Screen.FromControl(this).WorkingArea.Height - 40;
                picH = Math.Min(picH, Math.Max(200, screenH - ListMinH - 200));
                pic.SetBounds(0, 0, pw, picH);
                int gy = 4;
                for (int i = 0; i < 4; i++)
                {
                    texts[i].Width = pw - 52;
                    int h = TextRenderer.MeasureText(texts[i].Text, texts[i].Font, new Size(texts[i].Width, 0),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + 4;
                    badges[i].SetBounds(2, gy + 2, 38, 28);
                    texts[i].SetBounds(48, gy, pw - 52, h);
                    gy += Math.Max(h, 34) + 6;
                }
                int inner = Math.Max(picH, gy) + 4;     // both tabs are equally high, so nothing hops when switching
                int chrome = topTabs.Height - topTabs.DisplayRectangle.Height;
                if (topTabs.Height != inner + chrome) topTabs.Height = inner + chrome;
                // the two buttons belong to the preview: right above the list, next to its title
                maxBtn.SetBounds(Gap + leftW - 32, topTabs.Bottom + 6, 32, 28);
                listTitle.SetBounds(Gap, topTabs.Bottom + 9, 400, 22);
                list.Left = Gap;
                list.Top = maxBtn.Bottom + 4;
                list.Width = leftW;
                warn.Width = leftW;
                notice.Width = leftW;
                noticeTitle.Width = noticeText.Width = leftW - 24;
                foldBar.SetBounds(Gap + leftW, 10, Gap, Math.Max(0, ClientSize.Height - 20));
                FitColumns();
                copy.Left = Gap;
                quit.Left = Gap + leftW - quit.Width;
                Button upd = phone.UpdateButton;
                upd.SetBounds(copy.Right + 12, copy.Top, Math.Max(120, quit.Left - copy.Right - 24), copy.Height);

                // right: status, numbers, the two buttons, the tabs
                previewStatus.SetBounds(rx, 10, rw, 22);
                previewStats.Left = rx;
                previewStats.Width = rw;
                previewHint.Left = rx;
                previewHint.Width = rw;
                side.Left = rx;
                side.Width = rw;
                LayoutRight();

                // the window grows so that the whole page is visible; only a screen that is too small scrolls
                int sideNeed = Math.Max(SideMin, Math.Min(phone.PreferredSize.Height + 4,
                    Screen.FromControl(this).WorkingArea.Height - side.Top - 50));
                int rightNeed = side.Top + sideNeed + 10;   // also while folded: the window keeps its height
                int msgH = notice.Visible ? notice.Height : (warn.Visible ? warn.Height : 0);
                int leftNeed = list.Top + ListMinH + 12 + copy.Height + (msgH > 0 ? 10 + msgH : 0) + 10;
                int minH = Math.Max(rightNeed, leftNeed);
                Size minSize = SizeFromClientSize(new Size(settingsFolded ? 2 * Gap + LeftMin : 3 * Gap + LeftMin + RightMin, minH));
                minTrack = minSize;       // not MinimumSize: setting that activates the window and pushes it in front of the others

                if (WindowState == FormWindowState.Normal && ClientSize.Height != minH
                    && (lastAutoH < 0 || ClientSize.Height == lastAutoH || ClientSize.Height < minH))
                {
                    Size outer = SizeFromClientSize(new Size(ClientSize.Width, minH));
                    if (IsHandleCreated)
                        SetWindowPos(Handle, IntPtr.Zero, 0, 0, outer.Width, outer.Height, 0x0002 | 0x0004 | 0x0010);   // no move, no z-order, no activation
                    else
                        ClientSize = new Size(ClientSize.Width, minH);
                    lastAutoH = minH;
                }
                if (ClientSize.Height == minH) lastAutoH = minH;
                int sideH = Math.Max(SideMin, ClientSize.Height - side.Top - 10);
                if (side.Height != sideH) side.Height = sideH;
                int extra = Math.Max(0, ClientSize.Height - minH);
                int listH = ListMinH + extra + (minH - leftNeed);
                if (list.Height != listH) list.Height = listH;
                if (copy.Top != list.Bottom + 12)
                {
                    copy.Top = list.Bottom + 12;
                    quit.Top = copy.Top;
                    phone.UpdateButton.Top = copy.Top;
                }
                if (notice.Visible && notice.Top != copy.Bottom + 10) notice.Top = copy.Bottom + 10;
                else if (warn.Visible && warn.Top != copy.Bottom + 10) warn.Top = copy.Bottom + 10;
            }
            finally
            {
                inLayout = false;
            }
        }

        /// <summary>Folds the settings away or brings them back. A window that is not maximised gets narrower or wider
        /// by that column, so that the preview keeps its size.</summary>
        void ToggleSettings()
        {
            settingsFolded = !settingsFolded;
            Settings.SettingsFolded = settingsFolded;
            inLayout = true;            // one layout pass at the end, not one for every step
            try
            {
                ApplyFold();
                if (WindowState == FormWindowState.Normal)
                {
                    minTrack = Size.Empty;      // the old smallest size must not hold the window wide
                    int column = RightMin + Gap;
                    ClientSize = new Size(ClientSize.Width + (settingsFolded ? -column : column), ClientSize.Height);
                    Rectangle screen = Screen.FromControl(this).WorkingArea;
                    if (Right > screen.Right) Left = Math.Max(screen.Left, screen.Right - Width);
                }
            }
            finally { inLayout = false; }
            DoLayout();
        }

        void ApplyFold()
        {
            foreach (Control c in new Control[] { side, previewStatus, previewStats, previewHint }) c.Visible = !settingsFolded;
            foldBar.Folded = settingsFolded;
            tips.SetToolTip(foldBar, settingsFolded ? "Einstellungen ausklappen" : "Einstellungen wegklappen");
        }

        bool kioskOpen;

        void OpenKioskSetup()
        {
            if (kioskOpen) return;
            kioskOpen = true;
            try
            {
                using (KioskSetupForm f = new KioskSetupForm()) f.ShowDialog();
            }
            finally { kioskOpen = false; }
        }

        void ExitApp()
        {
            reallyExit = true;
            pv.Stop();
            foreach (ViewerForm v in new List<ViewerForm>(viewers.Values))
            {
                try { v.Close(); } catch (Exception) { }
            }
            tray.Visible = false;
            Application.Exit();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden && firstShow)
            {
                firstShow = false;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        void AskAutostart()
        {
            if (Autostart.Asked()) return;
            Autostart.MarkAsked();
            if (Autostart.IsOn()) return;
            string hint = Application.ExecutablePath.IndexOf("\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0
                ? "\n\nHinweis: Das Programm liegt gerade in einem temporären Ordner. Entpacke das Zip vorher an einen festen Ort, "
                  + "zum Beispiel nach Dokumente, und starte es von dort."
                : "";
            DialogResult r = MessageBox.Show(this,
                "Soll Guckerl Helper automatisch mit Windows starten?\n\n"
                + "Dann sind deine Kameras beim Start von OBS sofort unter ihren festen Adressen erreichbar. "
                + "Das Programm startet unauffällig neben der Uhr. Du kannst das jederzeit mit dem Häkchen im Fenster ändern." + hint,
                "Mit Windows starten?", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r == DialogResult.Yes) auto.Checked = true;
        }

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        Size minTrack = Size.Empty;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x0024 && !minTrack.IsEmpty)        // WM_GETMINMAXINFO: the smallest size the user may drag to
            {
                Marshal.WriteInt32(m.LParam, 24, minTrack.Width);
                Marshal.WriteInt32(m.LParam, 28, minTrack.Height);
            }
        }

        void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                tray.ShowBalloonTip(2000, "Guckerl Helper",
                    "Läuft weiter im Hintergrund. Zum Beenden: Rechtsklick auf das Symbol > Beenden.", ToolTipIcon.Info);
                return;
            }
            base.OnFormClosing(e);
        }

        void CopySelected()
        {
            if (list.SelectedItems.Count == 0) return;
            try { Clipboard.SetText(list.SelectedItems[0].SubItems[3].Text); } catch (Exception) { return; }
            copiedOnce = true;
            copiedAt = DateTime.Now;
            copy.Text = "Kopiert!";
        }

        void SetStep(int i, string state)
        {
            // state: done, current, future
            Color c = state == "done" ? Color.SeaGreen : (state == "current" ? Color.RoyalBlue : Color.Silver);
            badges[i].BackColor = c;
            badges[i].Text = state == "done" ? "OK" : (i + 1).ToString();
            texts[i].ForeColor = state == "future" ? Color.Gray : Color.Black;
            texts[i].Font = new Font("Segoe UI", 10f, state == "current" ? FontStyle.Bold : FontStyle.Regular);
        }

        static string FpsText(int v)
        {
            return v >= 61 ? "max" : v.ToString();
        }

        static bool TryParseFps(string text, out int v)
        {
            v = 0;
            string t = text.Trim().ToLowerInvariant();
            if (t == "max" || t == "unbegrenzt" || t == "inf" || t == "∞")
            {
                v = 61;
                return true;
            }
            int n;
            if (!int.TryParse(t, out n) || n < 0) return false;
            v = n > 60 ? 61 : n;
            return true;
        }

        void SetSync(int ms)
        {
            Hub.SyncMs = Hub.ClampSync(ms);
            Settings.SyncMs = Hub.SyncMs;
            ApplySmoothToControls();
        }

        /// <summary>The buffer is shown and typed in seconds, with comma or point.</summary>
        static string SyncText(int ms)
        {
            return (ms / 1000.0).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
        }

        void TakeSyncBox()
        {
            double v;
            if (double.TryParse(smoothBox.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out v))
            {
                Hub.SyncMs = Hub.ClampSync((int)Math.Round(Math.Min(v, 1000.0) * 1000));
                Settings.SyncMs = Hub.SyncMs;
            }
            smoothBox.Text = SyncText(Hub.SyncMs);
            ApplySmoothToControls();
        }

        void ApplySmoothToControls()
        {
            int sv = Hub.SyncMs / 100;
            if (smoothSlider.Value != sv) smoothSlider.Value = sv;
            // phones can only be synchronous when OBS gets them from this program, so a delay keeps the switching on
            if (Hub.SyncMs > 0) autoSwitch.Checked = true;
            autoSwitch.Enabled = Hub.SyncMs <= 0;

            string sb = SyncText(Hub.SyncMs);
            if (!smoothBox.Focused && smoothBox.Text != sb) smoothBox.Text = sb;
        }

        void ApplyFpsToControls()
        {
            if (fpsSlider.Value != fpsValue) fpsSlider.Value = fpsValue;
            if (!fpsBox.Focused && fpsBox.Text != FpsText(fpsValue)) fpsBox.Text = FpsText(fpsValue);
        }

        void SetFps(int v)
        {
            fpsValue = Math.Max(0, Math.Min(61, v));
            ApplyFpsToControls();
            fpsDebounce.Stop();
            fpsDebounce.Start();
        }

        void ShowFrame()
        {
            Interlocked.Exchange(ref framePending, 0);
            Bitmap b = pv.TakeFrame();
            if (b != null)
            {
                Image old = pic.Image;
                pic.Image = b;
                if (old != null) old.Dispose();
                shownTotal++;
            }
            else if (previewUrl == null && pic.Image != null)
            {
                Image old = pic.Image;
                pic.Image = null;
                old.Dispose();
            }
        }

        void UpdatePreview()
        {
            UpdateViewers();
            bool open = Visible && WindowState != FormWindowState.Minimized;
            string url = null;
            Cam cam = null;
            if (open && fpsValue > 0 && list.SelectedItems.Count > 0)
            {
                string key = list.SelectedItems[0].Tag as string;
                lock (Hub.Cams)
                {
                    if (key != null) Hub.Cams.TryGetValue(key, out cam);
                }
                if (cam != null)
                {
                    string q = fpsValue <= 60 ? "?fps=" + fpsValue : "";
                    url = Hub.DirectMode
                        ? "http://" + cam.Ip + ":" + cam.Port + "/video" + q
                        : "http://localhost:" + Hub.HttpPort + "/" + cam.Slug + "/video" + q;
                }
            }
            previewCam = cam;
            if (url == null)
            {
                if (previewUrl != null) pv.Stop();
                previewUrl = null;
            }
            else if (url != previewUrl)
            {
                pv.Start(url);
                previewUrl = url;
                shownTotal = 0;
                shownPrev = 0;
                shownFps = 0;
                shownTime = DateTime.Now;
            }
            ShowFrame();

            double secs = (DateTime.Now - shownTime).TotalSeconds;
            if (secs >= 0.9)
            {
                shownFps = (int)Math.Round((shownTotal - shownPrev) / secs);
                shownPrev = shownTotal;
                shownTime = DateTime.Now;
            }

            Relay rl = (previewUrl != null && !Hub.DirectMode && previewCam != null) ? Hub.RelayFor(previewCam) : null;
            string state = rl != null ? rl.State : pv.State;
            bool ok = previewUrl != null && state == "ok";
            int silent = Environment.TickCount - (rl != null ? rl.LastFrameTick : pv.LastFrameTick);
            if (fpsValue == 0)
            {
                previewStatus.ForeColor = Color.Gray;
                previewStatus.Text = "Kein Stream (0 FPS): Das Handy sendet nichts.";
            }
            else if (list.SelectedItems.Count == 0)
            {
                previewStatus.ForeColor = Color.Gray;
                previewStatus.Text = "Wähle links in der Liste eine Kamera aus.";
            }
            else if (ok && silent > 3000)
            {
                previewStatus.ForeColor = Color.DarkOrange;
                previewStatus.Text = "Verbunden, aber seit " + (silent / 1000) + " s kein Bild.";
            }
            else if (ok)
            {
                previewStatus.ForeColor = Color.SeaGreen;
                previewStatus.Text = "Bild kommt an.";
            }
            else if (state == "connecting")
            {
                previewStatus.ForeColor = Color.Gray;
                previewStatus.Text = "Verbinde mit dem Handy ...";
            }
            else
            {
                previewStatus.ForeColor = Color.DarkRed;
                previewStatus.Text = "Kein Bild vom Handy. App offen, selbes WLAN?";
            }

            PreviewStats st = rl != null ? rl.Stats : pv.Stats;
            if (ok && silent <= 3000 && st.Received > 0)
            {
                string hint = "";
                previewStats.ForeColor = Color.Black;
                double expected = fpsValue <= 60 ? Math.Min(st.Received, fpsValue) : st.Received;
                if (shownFps < expected * 0.8)
                {
                    hint = "Der PC zeigt weniger an, als ankommt.";
                }
                else if (st.MaxGapMs > 250)
                {
                    hint = "Pausen im Datenstrom (WLAN?).";
                }
                string way = rl != null && rl.ActiveIp.Length > 0 && previewCam != null
                    ? "Verbindung: " + Hub.PathLabel(previewCam, rl.ActiveIp) + "\n" : "";
                previewStats.Text = way + "Empfangen : " + st.Received + " Bilder/s\n"
                    + "Angezeigt : " + shownFps + " Bilder/s\n"
                    + "Datenrate : " + st.Mbit.ToString("0.0") + " Mbit/s (Ø " + st.AvgKb + " KB)\n"
                    + "Längste Pause: " + st.MaxGapMs + " ms";
                // a camera that is out of step matters most, whichever one the preview shows
                foreach (KeyValuePair<string, Cam> kv in Hub.Snapshot())
                {
                    string note = kv.Value.Relay != null ? kv.Value.Relay.SyncNote() : "";
                    if (note.Length > 0 && note != "synchron" && note != "nicht synchron") { hint = kv.Value.Name + ": " + note; break; }
                }
                previewHint.Text = hint;           // only the hint is orange, the numbers stay as they are
            }
            else
            {
                previewStats.ForeColor = Color.Gray;
                previewHint.Text = "";
                previewStats.Text = "Empfangen : –\nAngezeigt : –\nDatenrate : –\nLängste Pause: –";
            }
            LayoutRight();
        }

        /// <summary>Places everything below the preview from the real control sizes (they differ with the Windows scaling),
        /// so nothing overlaps and no gap remains.</summary>
        void LayoutRight()
        {
            int lines = previewStats.Text.Split((char)10).Length;
            previewStats.Height = Math.Max(lines, 5) * previewStats.Font.Height + 4;   // fixed room, otherwise everything below hops
            previewStatus.Top = 10;
            previewStats.Top = previewStatus.Bottom + 2;
            previewHint.Height = previewHint.Font.Height + 4;                           // the line for the hint is always reserved
            previewHint.Top = previewStats.Bottom;
            side.Top = previewHint.Bottom + 6;
        }

        /// <summary>Checks every phone seen lately: does its app fit this program? Fills versionMismatch and mismatchNames.</summary>
        void UpdateVersionInfo()
        {
            List<string> bad = new List<string>();
            foreach (KeyValuePair<string, Cam> kv in Hub.Snapshot())
            {
                if ((DateTime.Now - kv.Value.Seen).TotalSeconds > 60) continue;
                if (Hub.VersionFits(kv.Value.Version) < 0)
                    bad.Add(kv.Value.Name + " (App " + (kv.Value.Version.Length > 0 ? kv.Value.Version : "älter als 1.8") + ")");
            }
            versionMismatch = bad.Count > 0;
            mismatchNames = string.Join(", ", bad.ToArray());
        }

        /// <summary>Looks at the Windows Firewall in the background; asks the user before it changes anything.</summary>
        void CheckFirewall(bool automatic)
        {
            if (fwChecking) return;
            fwChecking = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string problem = FirewallFix.Check(Application.ExecutablePath);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        fwChecking = false;
                        if (problem == null)
                        {
                            if (!automatic)
                                MessageBox.Show(this, "Die Windows-Firewall lässt Guckerl Helper durch.",
                                    "Firewall", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }
                        AskFirewallFix(problem);
                    }));
                }
                catch (Exception) { fwChecking = false; }
            });
        }

        void AskFirewallFix(string problem)
        {
            fwAsked = true;
            DialogResult r = MessageBox.Show(this,
                "Die Windows-Firewall blockiert Guckerl Helper: " + problem + ".\n\n"
                + "Deshalb finden die Handys das Programm nicht. Soll das jetzt in Ordnung gebracht werden?\n\n"
                + "Windows fragt dafür einmal nach Administratorrechten. Es wird nur eine Regel für diese eine Datei angelegt:\n"
                + Application.ExecutablePath,
                "Firewall freigeben?", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            fwChecking = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = FirewallFix.RunElevated();
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        fwChecking = false;
                        if (ok)
                            MessageBox.Show(this, "Fertig. Die Handys sollten gleich in der Liste erscheinen.", "Firewall",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                        else
                            MessageBox.Show(this, "Die Freigabe hat nicht geklappt. Vielleicht wurde die Administrator-Abfrage von Windows abgebrochen. "
                                + "Du kannst es über das Symbol neben der Uhr (Rechtsklick, \"Firewall prüfen und freigeben\") erneut versuchen.",
                                "Firewall", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }));
                }
                catch (Exception) { fwChecking = false; }
            });
        }

        /// <summary>Is a drop-down list open somewhere in the window?</summary>
        static bool Choosing(Control c)
        {
            ComboBox box = c as ComboBox;
            if (box != null && box.DroppedDown) return true;
            foreach (Control child in c.Controls)
                if (Choosing(child)) return true;
            return false;
        }

        void Refresh_()
        {
            // nothing moves while a list is open, otherwise it closes or the highlight jumps away under the mouse
            if (Choosing(this)) return;
            if (!fwAsked && !fwChecking && (DateTime.Now - startedAt).TotalSeconds > 20)
            {
                int known;
                lock (Hub.Cams) { known = Hub.Cams.Count; }
                if (known == 0) CheckFirewall(true);
            }
            if (gridCheck.Checked != Hub.GridOn) gridCheck.Checked = Hub.GridOn;
            if (levelCheck.Checked != Hub.LevelOn) levelCheck.Checked = Hub.LevelOn;
            LevelSync.Tick();
            ApplySmoothToControls();
            string sel = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as string : null;
            // update the rows in place: clearing and refilling the list every second made it flicker
            List<KeyValuePair<string, Cam>> snapshot = new List<KeyValuePair<string, Cam>>(Hub.Snapshot());
            // only phones that are there right now (they report every 2 seconds); one that comes back reappears by itself
            snapshot.RemoveAll(delegate(KeyValuePair<string, Cam> s) { return (DateTime.Now - s.Value.Seen).TotalSeconds >= 12; });
            for (int i = 0; i < snapshot.Count; i++)
            {
                KeyValuePair<string, Cam> kv = snapshot[i];
                string bat = kv.Value.Battery;
                bool charging = bat.EndsWith("+");
                int percent;
                if (!int.TryParse(bat.TrimEnd('+'), out percent)) percent = -1;
                // the same steps as the bar on the phone: green above half, orange below, red from 20 percent; the marks say
                // it too, because the colour cannot be seen in the selected row
                string marks = charging ? "⚡" : (percent > 50 ? "" : (percent > 20 ? "!" : (percent > 10 ? "!!" : "!!!")));
                string[] texts = new string[]
                {
                    kv.Value.Name,
                    percent < 0 ? "–" : (marks.Length > 0 ? marks + "  " : "") + percent + " %",      // % always at the same place
                    Hub.ConnectionText(kv.Value),
                    Hub.UrlFor(kv.Key),
                    kv.Value.Version.Length > 0 ? kv.Value.Version : "älter"
                };
                Color baseColor = Color.Black;
                Color batteryColor = percent < 0 ? baseColor
                    : (charging || percent > 50 ? Color.Green : (percent > 20 ? Color.DarkOrange : Color.Red));
                Color versionColor = Hub.VersionFits(kv.Value.Version) < 0 ? Color.DarkOrange : baseColor;

                ListViewItem it = null;
                for (int j = 0; j < list.Items.Count; j++)
                {
                    if ((string)list.Items[j].Tag == kv.Key) { it = list.Items[j]; break; }
                }
                if (it == null)
                {
                    it = new ListViewItem(texts[0]);
                    for (int c = 1; c < texts.Length; c++) it.SubItems.Add(texts[c]);
                    it.UseItemStyleForSubItems = false;
                    it.Tag = kv.Key;
                    list.Items.Insert(Math.Min(i, list.Items.Count), it);
                }
                else if (list.Items.IndexOf(it) != i)
                {
                    bool wasSelected = it.Selected;
                    list.Items.Remove(it);
                    list.Items.Insert(Math.Min(i, list.Items.Count), it);
                    it.Selected = wasSelected;
                }
                for (int c = 0; c < texts.Length; c++)
                {
                    ListViewItem.ListViewSubItem si = it.SubItems[c];
                    if (si.Text != texts[c]) si.Text = texts[c];
                    Color want = c == 4 ? versionColor : (c == 1 ? batteryColor : baseColor);
                    if (si.ForeColor != want) si.ForeColor = want;
                }
            }
            // phones that are no longer known
            for (int j = list.Items.Count - 1; j >= 0; j--)
            {
                string key = (string)list.Items[j].Tag;
                bool known = false;
                foreach (KeyValuePair<string, Cam> kv in snapshot) if (kv.Key == key) { known = true; break; }
                if (!known) list.Items.RemoveAt(j);
            }
            if (wantSelect != null)
            {
                foreach (ListViewItem item in list.Items)
                    if ((string)item.Tag == wantSelect) { item.Selected = true; wantSelect = null; break; }
            }
            else if (sel == null && list.Items.Count == 1) list.Items[0].Selected = true;

            if (copy.Text == "Kopiert!" && (DateTime.Now - copiedAt).TotalSeconds > 3) copy.Text = "Adresse kopieren";

            bool[] done = new bool[4];
            done[0] = list.Items.Count > 0;
            done[1] = copiedOnce;
            done[2] = Hub.Redirects > 0;
            done[3] = done[2];
            if (Settings.StepsHidden < 0 && done[2]) { Settings.StepsHidden = 1; topTabs.SelectedIndex = 0; }   // setup finished: the preview comes first
            int cur = -1;
            for (int i = 0; i < 4; i++) { if (!done[i]) { cur = i; break; } }
            for (int i = 0; i < 4; i++)
                SetStep(i, done[i] ? "done" : (i == cur ? "current" : "future"));

            UpdateVersionInfo();
            UpdatePreview();
            SyncTabs();

            warn.ForeColor = Color.DarkRed;
            warn.Text = Hub.HttpError != null ? "Webserver konnte nicht starten (Port " + Hub.HttpPort + "): " + Hub.HttpError
                : (Hub.UdpError != null ? "Suche im Netzwerk nicht möglich: " + Hub.UdpError
                : (list.Items.Count == 0 ? "Noch keine Kamera gefunden. Ist die App auf dem Handy offen und im selben WLAN? "
                    + "Falls Windows nach der Firewall fragt: \"Zugriff zulassen\" für private Netzwerke bestätigen." : ""));

            // errors come first; otherwise a difference in versions gets the orange notice
            bool hasError = Hub.HttpError != null || Hub.UdpError != null;
            notice.Visible = versionMismatch && !hasError;
            if (notice.Visible)
            {
                noticeTitle.Text = "Achtung: Hilfsprogramm und Handy-App passen nicht zusammen";
                noticeText.Text = "Hilfsprogramm " + Hub.HelperVersion + "  ·  " + mismatchNames + ". Sende das Hilfsprogramm in der App neu "
                    + "(Menü \"PC-Programm senden\") oder aktualisiere die App, sonst können Funktionen fehlen.";
            }

            // no empty space: the window only grows when there is a message at the bottom
            // positions come from the real control sizes (they differ with the Windows scaling), so nothing gets cut off
            warn.Visible = !notice.Visible && warn.Text.Length > 0;
            if (notice.Visible)
            {
                int w = list.Width;
                Size room = new Size(w - 24, 0);
                TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
                int th = noticeTitle.Font.Height + 2;
                int xh = TextRenderer.MeasureText(noticeText.Text, noticeText.Font, room, wrap).Height + 4;
                noticeTitle.SetBounds(12, 8, w - 24, th);
                noticeText.SetBounds(12, 8 + th + 2, w - 24, xh);
                notice.Size = new Size(w, 8 + th + 2 + xh + 10);
                notice.Left = list.Left;
                if (!noticeShown)
                {
                    // only when it appears: doing this every second made the notice flicker
                    noticeShown = true;
                    notice.BringToFront();
                    notice.Invalidate();
                }
            }
            else if (warn.Text.Length > 0)
            {
                noticeShown = false;
                int w = list.Width;
                int wh = TextRenderer.MeasureText(warn.Text, warn.Font, new Size(w, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + 4;
                warn.Size = new Size(w, wh);
                warn.Left = list.Left;
            }
            DoLayout();

        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool headless = false;
            bool minimized = false;
            string syncArg = null;
            bool noNetwork = false;
            bool loopbackOnly = false;
            int demoPort = 0;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--headless") headless = true;
                else if (args[i] == "--minimized") minimized = true;
                else if (args[i] == "--autostart" && i + 1 < args.Length)
                {
                    Autostart.Set(args[i + 1] == "on");
                    return;
                }
                else if (args[i] == "--fix-firewall") Environment.Exit(FirewallFix.Fix(Application.ExecutablePath));
                else if (args[i] == "--firewall-test")
                {
                    // prints what the check says and the commands the fix would run; changes nothing
                    string exeArg = i + 1 < args.Length ? args[i + 1] : Application.ExecutablePath;
                    Console.WriteLine("check: " + (FirewallFix.Check(exeArg) ?? "ok"));
                    foreach (string line in FirewallFix.Commands(exeArg)) Console.WriteLine("netsh " + line);
                    return;
                }
                else if (args[i] == "--volatile") Settings.Volatile = true;
                else if (args[i] == "--no-network") noNetwork = true;                 // for tests: opens no port at all
                else if (args[i] == "--loopback-only") loopbackOnly = true;           // for tests: only the web server, and only on 127.0.0.1
                else if (args[i] == "--demo" && i + 1 < args.Length) int.TryParse(args[i + 1], out demoPort);   // a pretend phone at 127.0.0.1:<port>
                else if (args[i] == "--sync" && i + 1 < args.Length) syncArg = args[i + 1];
                else if (args[i] == "--port" && i + 1 < args.Length) int.TryParse(args[i + 1], out Hub.HttpPort);
                else if (args[i] == "--udp-port" && i + 1 < args.Length) int.TryParse(args[i + 1], out Hub.UdpPort);
                else if (args[i] == "--update-port" && i + 1 < args.Length) int.TryParse(args[i + 1], out UpdateServer.Port);
                else if (args[i] == "--update-dir" && i + 1 < args.Length) UpdateServer.Dir = args[i + 1];
            }
            // what happens when the program runs already is chosen by the user (tab "Programm")
            int startMode = Settings.StartMode;
            if (startMode == 2) CloseOtherInstances();
            bool created;
            Mutex mutex = new Mutex(true, "GuckerlHelper_single_" + Hub.HttpPort, out created);
            if (!created && startMode == 2)
            {
                // the closed one may still be shutting down: wait for it to let go
                try { created = mutex.WaitOne(5000); }
                catch (AbandonedMutexException) { created = true; }
            }
            if (!created && startMode != 1)
            {
                if (!headless) MessageBox.Show("Guckerl Helper l\u00E4uft bereits (Symbol neben der Uhr).");
                return;
            }
            // by default .NET allows only two connections to the same phone at once; the stream, the sound and the
            // remote control each need one
            ServicePointManager.DefaultConnectionLimit = 64;
            if (!Settings.Volatile) Autostart.FollowRename();
            Hub.SyncMs = Settings.SyncMs;
            Hub.GridOn = Settings.GridOn;
            Hub.LevelOn = Settings.LevelOn;
            int syncMs;
            if (syncArg != null && int.TryParse(syncArg, out syncMs)) Hub.SyncMs = Hub.ClampSync(syncMs);
            if (loopbackOnly) { Hub.StartHttp(); Hub.StartProbe(); }
            if (!noNetwork && !loopbackOnly)
            {
                Hub.StartUdp();
                Hub.StartHttp();
                UpdateServer.Start();
                Hub.StartProbe();
            }
            if (demoPort > 0)
            {
                int dp = demoPort;
                Thread demo = new Thread(delegate()
                {
                    while (true)
                    {
                        Hub.Register("Draufsicht", "127.0.0.1", dp, BuildInfo.Version);
                        Thread.Sleep(2000);
                    }
                });
                demo.IsBackground = true;
                demo.Start();
            }
            if (headless)
            {
                Thread.Sleep(Timeout.Infinite);
                return;
            }
            Application.EnableVisualStyles();
            Application.Run(new MainForm(minimized));
            GC.KeepAlive(mutex);
        }

        /// <summary>Ends every other running Guckerl Helper (any version, from any folder), like Start.bat does.</summary>
        static void CloseOtherInstances()
        {
            int me = Process.GetCurrentProcess().Id;
            List<Process> others = new List<Process>();
            foreach (Process pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.Id != me && pr.ProcessName.StartsWith("GuckerlHelper", StringComparison.OrdinalIgnoreCase)) others.Add(pr);
                    else pr.Dispose();
                }
                catch (Exception) { }
            }
            foreach (Process pr in others)
            {
                try
                {
                    pr.Kill();
                    pr.WaitForExit(5000);
                }
                catch (Exception) { }
                finally { pr.Dispose(); }
            }
        }
    }
}
