// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
// Guckerl Helper: finds Guckerl phones by name and gives OBS a fixed address per name.
// OBS opens http://localhost:9000/<name>/ and is redirected to the phone's current IP.
// Build: csc /target:winexe /win32icon:guckerl.ico /out:GuckerlHelper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll GuckerlHelper.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using Microsoft.Win32;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GuckerlHelper
{
    class Cam
    {
        public string Name;
        public string Ip;
        public int Port;
        public DateTime Seen;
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
        public const int UdpPort = 9876;
        public static int HttpPort = 9000;
        public static string UdpError;
        public static string HttpError;
        public static int Redirects;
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
                    Cam cam = new Cam();
                    cam.Name = name;
                    cam.Ip = ep.Address.ToString();
                    cam.Port = port;
                    cam.Seen = DateTime.Now;
                    lock (Cams)
                    {
                        Cams[Slug(name)] = cam;
                    }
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
                ThreadPool.QueueUserWorkItem(delegate { Handle(c); });
            }
        }

        static void Handle(HttpListenerContext c)
        {
            try
            {
                string rest = c.Request.RawUrl.TrimStart('/');
                int i = rest.IndexOfAny(new char[] { '/', '?' });
                string seg = i < 0 ? rest : rest.Substring(0, i);
                string tail = i < 0 ? "" : rest.Substring(i);
                if (tail.StartsWith("?")) tail = "/" + tail;
                seg = Uri.UnescapeDataString(seg);
                Cam cam = seg.Length == 0 ? null : Find(seg);
                if (cam != null)
                {
                    Interlocked.Increment(ref Redirects);
                    c.Response.StatusCode = 302;
                    c.Response.RedirectLocation = "http://" + cam.Ip + ":" + cam.Port + (tail.Length == 0 ? "/" : tail);
                    c.Response.Close();
                    return;
                }
                c.Response.StatusCode = seg.Length == 0 ? 200 : 404;
                byte[] body = Encoding.UTF8.GetBytes(IndexPage(seg));
                c.Response.ContentType = "text/html; charset=utf-8";
                c.Response.ContentLength64 = body.Length;
                c.Response.OutputStream.Write(body, 0, body.Length);
                c.Response.Close();
            }
            catch (Exception)
            {
                try { c.Response.Abort(); } catch (Exception) { }
            }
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
                    + "</a> (" + kv.Value.Ip + ")</li>");
            sb.Append("</ul>");
            return sb.ToString();
        }
    }

    /// <summary>Numbers measured on the received stream, refreshed once per second.</summary>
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

                // decode only when the window has taken the previous picture: otherwise the PC is the bottleneck
                bool decode;
                lock (sync) { decode = run == r && latest == null; }
                if (decode)
                {
                    Bitmap bmp;
                    using (MemoryStream ms = new MemoryStream(buf))
                    using (Image img = Image.FromStream(ms))
                    {
                        bmp = new Bitmap(img);
                    }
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

        public static int PreviewFps
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppKey))
                    {
                        if (k != null && k.GetValue("PreviewFps") != null) return Convert.ToInt32(k.GetValue("PreviewFps"));
                    }
                }
                catch (Exception) { }
                return 15;
            }
            set
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppKey))
                        k.SetValue("PreviewFps", value);
                }
                catch (Exception) { }
            }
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
        Preview pv = new Preview();
        PictureBox pic = new PictureBox();
        Label previewTitle = new Label();
        Label previewStatus = new Label();
        Label previewNote = new Label();
        CheckBox previewCheck = new CheckBox();
        Label previewStats = new Label();
        Label fpsLabel = new Label();
        Label fpsHint = new Label();
        TrackBar fpsSlider = new TrackBar();
        TextBox fpsBox = new TextBox();
        System.Windows.Forms.Timer fpsDebounce = new System.Windows.Forms.Timer();
        int fpsValue = 15;          // 0 = no stream, 1..60 = frames per second, 61 = unlimited
        int framePending;
        int shownTotal, shownPrev, shownFps;
        DateTime shownTime = DateTime.Now;
        string previewUrl;
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        NotifyIcon tray = new NotifyIcon();
        bool reallyExit;
        bool startHidden;
        bool firstShow = true;
        bool copiedOnce;
        DateTime copiedAt = DateTime.MinValue;

        static readonly string[] StepText = new string[]
        {
            "Schritt 1:  Öffne die Guckerl-App auf dem Handy (Handy und PC müssen im selben WLAN sein). "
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
            Text = "Guckerl Helper";
            ClientSize = new Size(1130, 590);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 10f);

            banner.Text = "EINMALIGE EINRICHTUNG – das machst du nur ein einziges Mal. Danach läuft alles von selbst.";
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
            list.Columns.Add("Kamera", 150);
            list.Columns.Add("IP des Handys", 130);
            list.Columns.Add("Adresse für OBS", 340);
            list.Columns.Add("Status", 110);
            list.SetBounds(14, 328, 772, 140);
            list.DoubleClick += delegate { CopySelected(); };
            Controls.Add(list);

            copy.Text = "Adresse kopieren";
            copy.SetBounds(14, 480, 190, 40);
            copy.Click += delegate { CopySelected(); };
            Controls.Add(copy);

            auto.Text = "Beim Windows-Start automatisch starten";
            auto.AutoSize = true;
            auto.Location = new Point(222, 490);
            auto.Checked = Autostart.IsOn();
            auto.CheckedChanged += delegate { Autostart.Set(auto.Checked); };
            Controls.Add(auto);

            quit.Text = "Programm beenden";
            quit.SetBounds(596, 480, 190, 40);
            quit.Click += delegate { ExitApp(); };
            Controls.Add(quit);

            previewTitle.Text = "Vorschau";
            previewTitle.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            previewTitle.SetBounds(814, 50, 300, 22);
            Controls.Add(previewTitle);

            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.Black;
            pic.SetBounds(814, 76, 300, 169);
            Controls.Add(pic);

            previewStatus.SetBounds(814, 250, 300, 22);
            Controls.Add(previewStatus);

            previewStats.Font = new Font("Consolas", 9f);
            previewStats.SetBounds(814, 274, 300, 96);
            Controls.Add(previewStats);

            fpsLabel.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            fpsLabel.SetBounds(814, 374, 300, 22);
            Controls.Add(fpsLabel);

            fpsSlider.Minimum = 0;
            fpsSlider.Maximum = 61;
            fpsSlider.TickFrequency = 10;
            fpsSlider.SmallChange = 1;
            fpsSlider.LargeChange = 5;
            fpsSlider.SetBounds(808, 396, 312, 45);
            fpsSlider.Scroll += delegate { SetFps(fpsSlider.Value); };
            Controls.Add(fpsSlider);

            fpsBox.TextAlign = HorizontalAlignment.Center;
            fpsBox.SetBounds(814, 446, 70, 26);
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
            Controls.Add(fpsBox);

            fpsHint.ForeColor = Color.DimGray;
            fpsHint.Text = "0 = aus, max = unbegrenzt";
            fpsHint.SetBounds(892, 449, 224, 22);
            Controls.Add(fpsHint);

            previewCheck.Text = "Vorschau anzeigen";
            previewCheck.AutoSize = true;
            previewCheck.Checked = true;
            previewCheck.Location = new Point(814, 482);
            Controls.Add(previewCheck);

            previewNote.ForeColor = Color.DimGray;
            previewNote.Text = "Der Regler bestimmt, wie viele Bilder pro Sekunde die Vorschau abruft. "
                + "OBS bekommt weiterhin das volle Bild, gleichzeitig und ungestört.";
            previewNote.SetBounds(814, 510, 300, 70);
            Controls.Add(previewNote);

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
            warn.SetBounds(14, 530, 772, 50);
            Controls.Add(warn);

            tray.Icon = AppIcon();
            this.Icon = tray.Icon;
            tray.Text = "Guckerl Helper";
            tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Öffnen", null, delegate { ShowWindow(); });
            menu.Items.Add("Beenden", null, delegate { ExitApp(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowWindow(); };

            Shown += delegate { AskAutostart(); };

            timer.Interval = 1000;
            timer.Tick += delegate { Refresh_(); };
            timer.Start();
            Refresh_();
        }

        static System.Drawing.Icon AppIcon()
        {
            try
            {
                System.Drawing.Icon i = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (i != null) return i;
            }
            catch (Exception) { }
            return SystemIcons.Application;
        }

        void ExitApp()
        {
            reallyExit = true;
            pv.Stop();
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
            try { Clipboard.SetText(list.SelectedItems[0].SubItems[2].Text); } catch (Exception) { return; }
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

        void ApplyFpsToControls()
        {
            if (fpsSlider.Value != fpsValue) fpsSlider.Value = fpsValue;
            if (!fpsBox.Focused) fpsBox.Text = FpsText(fpsValue);
            fpsLabel.Text = "Bildrate der Vorschau: "
                + (fpsValue == 0 ? "aus (0 FPS)" : (fpsValue >= 61 ? "unbegrenzt" : fpsValue + " FPS"));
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
            bool open = Visible && WindowState != FormWindowState.Minimized;
            string url = null;
            Cam cam = null;
            if (previewCheck.Checked && open && fpsValue > 0 && list.SelectedItems.Count > 0)
            {
                string key = list.SelectedItems[0].Tag as string;
                lock (Hub.Cams)
                {
                    if (key != null) Hub.Cams.TryGetValue(key, out cam);
                }
                if (cam != null)
                    url = "http://" + cam.Ip + ":" + cam.Port + "/video" + (fpsValue <= 60 ? "?fps=" + fpsValue : "");
            }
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

            bool ok = previewUrl != null && pv.State == "ok";
            int silent = Environment.TickCount - pv.LastFrameTick;
            if (!previewCheck.Checked)
            {
                previewStatus.ForeColor = Color.Gray;
                previewStatus.Text = "Vorschau ausgeschaltet.";
            }
            else if (fpsValue == 0)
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
            else if (pv.State == "connecting")
            {
                previewStatus.ForeColor = Color.Gray;
                previewStatus.Text = "Verbinde mit dem Handy ...";
            }
            else
            {
                previewStatus.ForeColor = Color.DarkRed;
                previewStatus.Text = "Kein Bild vom Handy. App offen, selbes WLAN?";
            }

            PreviewStats st = pv.Stats;
            if (ok && silent <= 3000 && st.Received > 0)
            {
                string hint = "";
                previewStats.ForeColor = Color.Black;
                if (shownFps < st.Received * 0.8)
                {
                    hint = "\nDer PC zeigt weniger an, als ankommt.";
                    previewStats.ForeColor = Color.DarkOrange;
                }
                else if (st.MaxGapMs > 250)
                {
                    hint = "\nPausen im Datenstrom (WLAN?).";
                    previewStats.ForeColor = Color.DarkOrange;
                }
                previewStats.Text = "Empfangen : " + st.Received + " Bilder/s\n"
                    + "Angezeigt : " + shownFps + " Bilder/s\n"
                    + "Datenrate : " + st.Mbit.ToString("0.0") + " Mbit/s (Ø " + st.AvgKb + " KB)\n"
                    + "Längste Pause: " + st.MaxGapMs + " ms" + hint;
            }
            else
            {
                previewStats.ForeColor = Color.Gray;
                previewStats.Text = "Empfangen : –\nAngezeigt : –\nDatenrate : –\nLängste Pause: –";
            }
        }

        void Refresh_()
        {
            string sel = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as string : null;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (KeyValuePair<string, Cam> kv in Hub.Snapshot())
            {
                bool online = (DateTime.Now - kv.Value.Seen).TotalSeconds < 10;
                ListViewItem it = new ListViewItem(kv.Value.Name);
                it.SubItems.Add(kv.Value.Ip);
                it.SubItems.Add(Hub.UrlFor(kv.Key));
                it.SubItems.Add(online ? "online" : "nicht erreichbar");
                it.ForeColor = online ? Color.Black : Color.Gray;
                it.Tag = kv.Key;
                it.Selected = kv.Key == sel;
                list.Items.Add(it);
            }
            if (sel == null && list.Items.Count == 1) list.Items[0].Selected = true;
            list.EndUpdate();

            if (copy.Text == "Kopiert!" && (DateTime.Now - copiedAt).TotalSeconds > 3) copy.Text = "Adresse kopieren";

            bool[] done = new bool[4];
            done[0] = list.Items.Count > 0;
            done[1] = copiedOnce;
            done[2] = Hub.Redirects > 0;
            done[3] = done[2];
            int cur = -1;
            for (int i = 0; i < 4; i++) { if (!done[i]) { cur = i; break; } }
            for (int i = 0; i < 4; i++)
                SetStep(i, done[i] ? "done" : (i == cur ? "current" : "future"));

            UpdatePreview();

            warn.Text = Hub.HttpError != null ? "Webserver konnte nicht starten (Port " + Hub.HttpPort + "): " + Hub.HttpError
                : (Hub.UdpError != null ? "Suche im Netzwerk nicht möglich: " + Hub.UdpError
                : (list.Items.Count == 0 ? "Noch keine Kamera gefunden. Ist die App auf dem Handy offen und im selben WLAN? "
                    + "Falls Windows nach der Firewall fragt: \"Zugriff zulassen\" für private Netzwerke bestätigen." : ""));
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool headless = false;
            bool minimized = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--headless") headless = true;
                else if (args[i] == "--minimized") minimized = true;
                else if (args[i] == "--autostart" && i + 1 < args.Length)
                {
                    Autostart.Set(args[i + 1] == "on");
                    return;
                }
                else if (args[i] == "--port" && i + 1 < args.Length) int.TryParse(args[i + 1], out Hub.HttpPort);
            }
            bool created;
            Mutex mutex = new Mutex(true, "GuckerlHelper_single_" + Hub.HttpPort, out created);
            if (!created)
            {
                if (!headless) MessageBox.Show("Guckerl Helper l00E4uft bereits (Symbol neben der Uhr).");
                return;
            }
            Hub.StartUdp();
            Hub.StartHttp();
            if (headless)
            {
                Thread.Sleep(Timeout.Infinite);
                return;
            }
            Application.EnableVisualStyles();
            Application.Run(new MainForm(minimized));
            GC.KeepAlive(mutex);
        }
    }
}
