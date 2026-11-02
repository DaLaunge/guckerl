// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
// Guckerl Helper: finds Guckerl phones by name and gives OBS a fixed address per name.
// OBS opens http://localhost:9000/<name>/ and is redirected to the phone's current IP.
// Build: csc /target:winexe /win32icon:guckerl.ico /out:GuckerlHelper.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll GuckerlHelper.cs
using System;
using System.Collections.Generic;
using System.Drawing;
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
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        NotifyIcon tray = new NotifyIcon();
        bool reallyExit;
        bool startHidden;
        bool firstShow = true;
        bool copiedOnce;
        DateTime copiedAt = DateTime.MinValue;

        static readonly string[] StepText = new string[]
        {
            "Schritt 1:  Öffne die WiFi-Cam-App auf dem Handy (Handy und PC müssen im selben WLAN sein). "
                + "Tippe auf das Menü-Symbol (≡) und gib der Kamera einen Namen, zum Beispiel \"Küche\". "
                + "Sobald die App offen ist, erscheint die Kamera unten in der Liste.",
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
            ClientSize = new Size(800, 590);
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
