using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ProjectCounty.Launcher
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--verify")
            {
                try { InstallCheck.Run().GetAwaiter().GetResult(); return 0; }
                catch (Exception error)
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "ProjectCountyLauncher.verify.log"), error.ToString());
                    return 1;
                }
            }
            using (var single = new Mutex(false, @"Local\ProjectCountyLauncher"))
            {
                bool owned;
                try { owned = single.WaitOne(0); }
                catch (AbandonedMutexException) { owned = true; }
                if (!owned)
                {
                    MessageBox.Show("Project County Launcher is already open.", "Project County");
                    return 0;
                }
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new LauncherWindow());
                }
                finally { single.ReleaseMutex(); }
            }
            return 0;
        }
    }

    internal sealed class LauncherWindow : Form
    {
        static readonly Color Background = Color.FromArgb(15,23,30);
        static readonly Color Card = Color.FromArgb(23,34,43);
        static readonly Color White = Color.FromArgb(237,246,249);
        static readonly Color Muted = Color.FromArgb(164,188,197);
        static readonly Color Mint = Color.FromArgb(147,225,195);

        readonly BuildService service = new BuildService(BuildService.DefaultStore);
        readonly Button main, check, uninstall, classic;
        readonly Label status, version, notes;
        readonly Bitmap brandLogo;
        readonly Icon windowIcon;
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer { Interval = 300000 };
        GameVersion latest;
        bool busy;
        bool waitingForGame;
        string installed;

        public LauncherWindow()
        {
            Text = "Project County Launcher";
            windowIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Icon = windowIcon;
            using (var stream = typeof(LauncherWindow).Assembly.GetManifestResourceStream("ProjectCounty.Launcher.Logo.png"))
            using (var bitmap = new Bitmap(stream))
                brandLogo = new Bitmap(bitmap);
            BackColor = Background;
            ForeColor = White;
            Font = new Font("Segoe UI", 10);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(700,570);
            ClientSize = new Size(900,590);
            AutoScaleMode = AutoScaleMode.Dpi;

            var layout = new LauncherBackdrop {
                Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 3, RowCount = 4
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 152));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            Controls.Add(layout);
            var heading = MakeLabel("PROJECT COUNTY  /  LAUNCHER", 12, Mint, true);
            heading.TextAlign = ContentAlignment.MiddleLeft;
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent,
                ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,46));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            header.Controls.Add(new PictureBox { Image = brandLogo, SizeMode = PictureBoxSizeMode.Zoom,
                Dock = DockStyle.Fill, Margin = new Padding(0,6,7,8), BackColor = Color.Transparent },0,0);
            header.Controls.Add(heading,1,0);
            layout.Controls.Add(header,0,0);
            layout.SetColumnSpan(header,3);

            var panorama = new MapBanner { Dock = DockStyle.Fill, Margin = new Padding(0,0,0,14) };
            layout.Controls.Add(panorama,0,1);
            layout.SetColumnSpan(panorama,3);

            var news = new TableLayoutPanel {
                Dock = DockStyle.Fill, BackColor = Card, Padding = new Padding(15,10,15,10),
                ColumnCount = 1, RowCount = 2, Margin = new Padding(0,0,8,0)
            };
            news.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
            news.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            news.Controls.Add(MakeLabel("What’s new",17,White,true),0,0);
            notes = MakeLabel("Fetching the latest Windows build from GitHub…", 11, Muted, false);
            notes.AutoEllipsis = true;
            news.Controls.Add(notes,0,1);
            layout.Controls.Add(news,0,2);

            var actions = new TableLayoutPanel {
                Dock = DockStyle.Fill, BackColor = Card, Padding = new Padding(14,8,14,10),
                ColumnCount = 1, RowCount = 4, Margin = new Padding(8,0,0,0)
            };
            actions.RowStyles.Add(new RowStyle(SizeType.Absolute,52));
            actions.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
            actions.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
            actions.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            main = MakeButton("Install game",true);
            check = MakeButton("Check for updates",false);
            uninstall = MakeButton("Uninstall game",false);
            actions.Controls.Add(main,0,0);
            actions.Controls.Add(check,0,1);
            actions.Controls.Add(uninstall,0,2);
            layout.Controls.Add(actions,1,2);

            var support = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Card,
                Padding = new Padding(14,8,14,10), Margin = new Padding(8,0,0,0) };
            var crashes = MakeButton("Open crash reports",false);
            crashes.Dock = DockStyle.None;
            crashes.AutoSize = true;
            crashes.MinimumSize = new Size(158,38);
            crashes.Click += (s,e) => OpenCrashReports();
            support.Controls.Add(crashes);
            classic = MakeButton("Play Unity Classic",false);
            classic.AutoSize = true;
            classic.Dock = DockStyle.None;
            classic.MinimumSize = new Size(158,38);
            classic.Visible = false;
            classic.Click += async (s,e) => await PlayOrInstall(true);
            support.SetFlowBreak(crashes,true);
            support.Controls.Add(classic);
            layout.Controls.Add(support,2,2);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = Color.Transparent };
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute,37));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute,33));
            status = MakeLabel("Checking GitHub…", 11, White, true);
            status.TextAlign = ContentAlignment.BottomLeft;
            status.AutoEllipsis = true;
            version = MakeLabel("",10,Muted,false);
            version.TextAlign = ContentAlignment.MiddleLeft;
            footer.Controls.Add(status,0,0);
            footer.Controls.Add(version,0,1);
            layout.Controls.Add(footer,0,3);
            layout.SetColumnSpan(footer,3);

            Shown += async (s,e) => { await Check(true); poll.Start(); };
            poll.Tick += async (s,e) => {
                if (!busy && (!waitingForGame || !service.IsPlaying())) await Check(true);
            };
            check.Click += async (s,e) => await Check(true);
            main.Click += async (s,e) => await PlayOrInstall();
            uninstall.Click += (s,e) => UninstallGame();
            FormClosing += (s,e) => {
                if (busy) { e.Cancel = true; status.Text = "Wait for the current operation to finish."; }
                else { poll.Dispose(); service.Dispose(); }
            };
            SetControls();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            if (brandLogo != null) brandLogo.Dispose();
            if (windowIcon != null) windowIcon.Dispose();
        }

        static Label MakeLabel(string value, float size, Color color, bool bold)
        {
            return new Label {
                Text = value, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = color, BackColor = Color.Transparent, Dock = DockStyle.Fill, Margin = new Padding(0)
            };
        }

        static Button MakeButton(string title,bool primary)
        {
            var result = new Button {
                Text = title, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, Margin = new Padding(0,5,0,3),
                BackColor = primary ? Mint : Color.FromArgb(34,50,60),
                ForeColor = primary ? Background : White, Font = new Font("Segoe UI",11,FontStyle.Bold)
            };
            result.FlatAppearance.BorderSize = 0;
            result.Cursor = Cursors.Hand;
            return result;
        }

        void SetControls()
        {
            main.Enabled = !busy && (installed != null || latest != null);
            check.Enabled = !busy;
            uninstall.Enabled = !busy && installed != null;
            bool unreal = installed != null && service.HasUnreal(installed);
            classic.Visible = unreal && service.HasClassic(installed);
            classic.Enabled = !busy && unreal;
            main.Text = installed == null ? "Install game" : unreal ? "Play Unreal" : "Play";
            version.Text = (installed == null ? "No local installation" : "Installed build " + installed.Substring(0,7)) +
                (latest == null ? "" : "   |   Latest build " + latest.ShortSha);
            poll.Interval = waitingForGame ? 12000 : 300000;
        }

        void OpenCrashReports()
        {
            string path = Path.Combine(Path.GetTempPath(),"Project County","Project County Terrain Workshop","Crashes");
            try
            {
                if (!Directory.Exists(path))
                {
                    status.Text = "No crash reports on this computer.";
                    return;
                }
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception error) { status.Text = "Couldn’t open crash reports. " + error.Message; }
        }

        async Task Check(bool autoUpdate)
        {
            if (busy) return;
            busy = true;
            status.Text = "Checking GitHub…";
            SetControls();
            try
            {
                installed = service.InstalledSha();
                latest = await service.Latest();
                service.RememberInstalledRelease(latest);
                string releaseNotes = latest.Notes.Replace("\r", "");
                notes.Text = releaseNotes.Length > 420 ? releaseNotes.Substring(0,417)+"…" : releaseNotes;
                waitingForGame = false;
                if (installed != null && installed != latest.Sha && autoUpdate)
                {
                    if (service.IsPlaying())
                    {
                        waitingForGame = true;
                        status.Text = "Update ready. Installation starts after the game closes.";
                    }
                    else await InstallLatest();
                }
                else status.Text = installed == null ? "Ready to install from GitHub." : "You’re running the latest build.";
            }
            catch (Exception error)
            {
                status.Text = "Couldn’t check or update. " + error.Message;
                if (latest == null) notes.Text = "Release notes become available when the launcher connects to GitHub.";
            }
            finally { busy = false; SetControls(); }
        }

        async Task InstallLatest()
        {
            status.Text = "Preparing the Windows build…";
            await service.Install(latest, new Progress<string>(text => status.Text = text));
            installed = service.InstalledSha();
            status.Text = "Build " + latest.ShortSha + " is ready to play.";
        }

        async Task PlayOrInstall(bool useClassic = false)
        {
            if (busy) return;
            if (installed != null)
            {
                try
                {
                    if (service.IsPlaying()) { status.Text = "Project County is already running."; return; }
                    service.Play(useClassic);
                    status.Text = !useClassic && service.HasUnreal(installed)
                        ? "Opening Mil Caminos. First launch prepares the Unreal player."
                        : "Project County launched.";
                }
                catch (Exception error) { status.Text = error.Message; }
                return;
            }
            if (latest == null) return;
            busy = true;
            SetControls();
            try { await InstallLatest(); }
            catch (Exception error) { status.Text = "Install failed. " + error.Message; }
            finally { busy = false; SetControls(); }
        }

        void UninstallGame()
        {
            if (MessageBox.Show(this, "Remove the launcher-installed game files? Your saves will remain.",
                "Uninstall Project County", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                service.Uninstall();
                installed = null;
                waitingForGame = false;
                status.Text = "Game uninstalled. Saves kept.";
            }
            catch (Exception error)
            {
                status.Text = "Uninstall failed. " + error.Message;
            }
            SetControls();
        }

        sealed class LauncherBackdrop : TableLayoutPanel
        {
            readonly Bitmap art;

            public LauncherBackdrop()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
                using (var stream = typeof(Program).Assembly.GetManifestResourceStream("ProjectCounty.Launcher.CedarCoastPanorama.jpg"))
                using (var original = Image.FromStream(stream))
                    art = new Bitmap(original);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                Rectangle rect = ClientRectangle;
                if (rect.Width == 0 || rect.Height == 0) return;
                Graphics g = e.Graphics;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float scale = Math.Max(rect.Width/(float)art.Width,rect.Height/(float)art.Height);
                float w = art.Width*scale, h = art.Height*scale;
                g.DrawImage(art,new RectangleF((rect.Width-w)*.68f,(rect.Height-h)*.53f,w,h));
                using (var overlay = new LinearGradientBrush(rect, Color.FromArgb(205,9,21,28),
                    Color.FromArgb(0,9,21,28),0f))
                    g.FillRectangle(overlay,rect);
                using (var shade = new LinearGradientBrush(rect, Color.FromArgb(0,9,21,28),
                    Color.FromArgb(185,9,21,28),90f))
                    g.FillRectangle(shade,rect);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) art.Dispose();
                base.Dispose(disposing);
            }
        }

        sealed class MapBanner : Panel
        {
            public MapBanner() { DoubleBuffered = true; BackColor = Color.Transparent; }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                using (var kicker = new Font("Segoe UI",12,FontStyle.Bold))
                    TextRenderer.DrawText(g,"CEDAR COAST",kicker,new Point(0,20),Mint);
                using (var big = new Font("Segoe UI",32,FontStyle.Bold))
                    TextRenderer.DrawText(g,"Project County",big,new Point(-4,40),White);
            }
        }
    }
}
