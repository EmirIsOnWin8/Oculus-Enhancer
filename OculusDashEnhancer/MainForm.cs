using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    public enum OculusWeight
    {
        Thin,
        Light,
        Normal,
        Regular,
        SemiBold,
        DemiBold,
        Bold
    }

    public partial class MainForm : Form
    {
        class NoClickFadeForm : Form
        {
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x20 | 0x08000000; // WS_EX_TRANSPARENT | WS_EX_NOACTIVATE
                    return cp;
                }
            }
        }

        static readonly Color HeadColor = Color.White;
        static readonly Color SmallColor = Color.FromArgb(162, 162, 168);

        static readonly Dictionary<OculusWeight, FontFamily> OculusFamilies =
            new Dictionary<OculusWeight, FontFamily>();
        static readonly List<PrivateFontCollection> FontCollections =
            new List<PrivateFontCollection>();
        static readonly List<IntPtr> FontMemPtrs =
            new List<IntPtr>();
        static bool fontsLoaded;

        static readonly Font HeadFont = FontWithWeight(25f, OculusWeight.Regular);
        static readonly Font SmallFont = FontWithWeight(11f, OculusWeight.Regular);

        private VideoBackground finishVideo;
        private bool finishLoaded;
        private Image cv1TopImage;
        private Form fadeWindow;

        static void LoadOculusWeights()
        {
            if (fontsLoaded) return;
            fontsLoaded = true;

            var map = new[]
            {
                new { Weight = OculusWeight.Bold,     File = "OculusSans-Bold.ttf" },
                new { Weight = OculusWeight.SemiBold, File = "OculusSans-SemiBold.ttf" },
                new { Weight = OculusWeight.DemiBold, File = "OculusSans-DemiBold.ttf" },
                new { Weight = OculusWeight.Regular,  File = "OculusSans-Regular.ttf" },
                new { Weight = OculusWeight.Normal,   File = "OculusSans-Normal.ttf" },
                new { Weight = OculusWeight.Light,    File = "OculusSans-Light.ttf" },
                new { Weight = OculusWeight.Thin,     File = "OculusSans-Thin.ttf" },
            };

            foreach (var item in map)
            {
                try
                {
                    if (!Res.Exists(item.File)) continue;
                    using (var s = Res.Open(item.File))
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        byte[] bytes = ms.ToArray();
                        if (bytes.Length == 0) continue;

                        IntPtr ptr = Marshal.AllocCoTaskMem(bytes.Length);
                        Marshal.Copy(bytes, 0, ptr, bytes.Length);
                        FontMemPtrs.Add(ptr);

                        var pfc = new PrivateFontCollection();
                        pfc.AddMemoryFont(ptr, bytes.Length);
                        FontCollections.Add(pfc);

                        if (pfc.Families.Length > 0)
                            OculusFamilies[item.Weight] = pfc.Families[0];
                    }
                }
                catch { }
            }
        }

        public static Font FontWithWeight(float size, OculusWeight weight, FontStyle style = FontStyle.Regular)
        {
            LoadOculusWeights();

            OculusWeight[] order;
            switch (weight)
            {
                case OculusWeight.Bold:
                    order = new[] { OculusWeight.Bold, OculusWeight.SemiBold, OculusWeight.DemiBold, OculusWeight.Regular };
                    break;
                case OculusWeight.SemiBold:
                    order = new[] { OculusWeight.SemiBold, OculusWeight.DemiBold, OculusWeight.Bold, OculusWeight.Regular };
                    break;
                case OculusWeight.DemiBold:
                    order = new[] { OculusWeight.DemiBold, OculusWeight.SemiBold, OculusWeight.Regular };
                    break;
                case OculusWeight.Light:
                    order = new[] { OculusWeight.Light, OculusWeight.Normal, OculusWeight.Regular };
                    break;
                case OculusWeight.Thin:
                    order = new[] { OculusWeight.Thin, OculusWeight.Light, OculusWeight.Regular };
                    break;
                default:
                    order = new[] { OculusWeight.Regular, OculusWeight.Normal, OculusWeight.Light };
                    break;
            }

            foreach (var w in order)
            {
                FontFamily fam;
                if (OculusFamilies.TryGetValue(w, out fam))
                {
                    FontStyle usable = fam.IsStyleAvailable(style) ? style : FontStyle.Regular;
                    try { return new Font(fam, size, usable); }
                    catch { }
                }
            }

            return new Font("Segoe UI", size, style);
        }

        const int W = 1024, H = 768;
        static Color Hx(string hex) { return ColorTranslator.FromHtml(hex); }

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.Style |= 0x20000; return cp; }
        }

        GradientPanel p0, p1, pInstall, pManagerInstall, pUpdate, pEnd;
        const int PG_SPLASH = 0, PG_WELCOME = 1, PG_INSTALL = 2, PG_MANAGER_INSTALL = 3,
                  PG_INTRO = 4, PG_DL = 5, PG_INST_PICK = 6, PG_INST = 7, PG_READY = 8,
                  PG_END = 9, PG_UPDATE = 10;
        GradientPanel[] pages;
        int cur;
        bool busy;
        Image splashLogo;

        // Kept for HomeSetup.cs compatibility (SupportDir/WorldsExe)
        string dashRoot = @"C:\Program Files\Oculus\Support\oculus-dash";
        string managerDriveLetter = "C";
        string homeDriveLetter = "C";

        Label mgrDriveValueLabel;
        RadioToggle mgrShortcutToggle;
        Label mgrStatusLabel, mgrPathLabel;
        ProgressBarLite mgrBar;
        FlatButton mgrInstallBtn, mgrContinueBtn;
        Label updateDescLabel;
        LinkLabel updateLinkLabel;
        string latestReleaseUrl = ReleaseInfo.ReleasesPageUrl;

        readonly CancellationTokenSource formCts = new CancellationTokenSource();
        CancellationTokenSource mgrCts;

        public MainForm()
        {
            Text = "Oculus Link Enhancer Installer";
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(W, H);
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            DoubleBuffered = true;

            finishVideo = new VideoBackground { Bounds = new Rectangle(0, 0, W, H), Visible = false };
            finishVideo.FrameChanged += (s, e) =>
            {
                if (cur != PG_SPLASH && cur != PG_WELCOME && cur != PG_INSTALL && cur != PG_END && cur != PG_UPDATE)
                    SyncBackgroundFrame();
            };

            BuildPage0();
            BuildPage1();
            BuildPageInstall();
            BuildPageManagerInstall();
            BuildHomePages();
            BuildPage3();
            BuildPageUpdateRequired();

            pages = new[]
            {
                p0, p1, pInstall, pManagerInstall,
                pIntro, pDl, pInstPick, pInst, pReady,
                pEnd, pUpdate
            };

            InitFadeWindow();

            Move += (s, e) => SyncFadeWindowBounds();
            Resize += (s, e) => SyncFadeWindowBounds();
            Activated += (s, e) => { if (fadeWindow != null && fadeWindow.Visible) fadeWindow.TopMost = false; };
            FormClosed += (s, e) =>
            {
                formCts.Cancel();
                if (mgrCts != null) mgrCts.Cancel();
                CleanupFonts();
            };

            Show(PG_SPLASH);
        }

        static void CleanupFonts()
        {
            foreach (var pfc in FontCollections) { try { pfc.Dispose(); } catch { } }
            FontCollections.Clear();
            OculusFamilies.Clear();

            foreach (var ptr in FontMemPtrs) { try { Marshal.FreeCoTaskMem(ptr); } catch { } }
            FontMemPtrs.Clear();
            fontsLoaded = false;
        }

        void InitFadeWindow()
        {
            fadeWindow = new NoClickFadeForm
            {
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                BackColor = Color.Black,
                Opacity = 0.0,
                Enabled = true,
                Owner = this
            };
            SyncFadeWindowBounds();
        }

        void SyncFadeWindowBounds()
        {
            if (fadeWindow == null || fadeWindow.IsDisposed || !IsHandleCreated) return;
            var screenPt = PointToScreen(Point.Empty);
            fadeWindow.Bounds = new Rectangle(screenPt.X, screenPt.Y, ClientSize.Width, ClientSize.Height);
        }

        async Task SetFadeOpacity(double from, double to, int ms)
        {
            if (fadeWindow == null || fadeWindow.IsDisposed) return;
            SyncFadeWindowBounds();
            if (!fadeWindow.Visible)
            {
                fadeWindow.Opacity = Math.Max(0.0, Math.Min(1.0, from));
                fadeWindow.Show(this);
            }

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                double t = Math.Min(1.0, (double)sw.ElapsedMilliseconds / ms);
                fadeWindow.Opacity = from + (to - from) * t;
                await Task.Delay(12);
            }

            fadeWindow.Opacity = Math.Max(0.0, Math.Min(1.0, to));
            if (to <= 0.001)
                fadeWindow.Hide();
        }

        async Task GoTo(int page)
        {
            if (busy || page == cur) return;
            busy = true;

            await SetFadeOpacity(0.0, 1.0, 220);

            Show(page);
            SyncBackgroundFrame();
            Refresh();

            await SetFadeOpacity(1.0, 0.0, 220);

            busy = false;
            SyncBackgroundFrame();
        }

        void SyncBackgroundFrame()
        {
            if (busy || pages == null || cur < 0 || cur >= pages.Length) return;
            var active = pages[cur];

            if (cur == PG_SPLASH || cur == PG_END || cur == PG_UPDATE)
            {
                finishVideo.SetLoopPaused(true);
                if (active.BackgroundFrame != null) { active.BackgroundFrame = null; active.Invalidate(false); }
                return;
            }

            if (cur == PG_WELCOME || cur == PG_INSTALL)
            {
                finishVideo.SetLoopPaused(true);
                if (active.BackgroundFrame != cv1TopImage) { active.BackgroundFrame = cv1TopImage; active.Invalidate(false); }
                return;
            }

            finishVideo.SetLoopPaused(false);
            var frame = finishLoaded ? finishVideo.CurrentFrame : null;
            if (active.BackgroundFrame != frame) { active.BackgroundFrame = frame; active.Invalidate(false); }
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);

            try { cv1TopImage = Res.LoadImage("cv1_top.png"); }
            catch { try { cv1TopImage = Res.LoadImage("cv1_top.jpg"); } catch { } }

            finishLoaded = finishVideo.LoadFramesFromResources("FinishAnim", 601);
            SyncBackgroundFrame();

            Task<UpdateCheckResult> updateTask = GitHubReleaseChecker.CheckForPreReleaseUpdateAsync(ReleaseInfo.CurrentVersion);

            await Task.Delay(1500);
            UpdateCheckResult update = await updateTask;

            if (update != null && update.UpdateRequired)
            {
                latestReleaseUrl = string.IsNullOrWhiteSpace(update.HtmlUrl) ? ReleaseInfo.ReleasesPageUrl : update.HtmlUrl;
                updateDescLabel.Text =
                    "Looks like you\u2019re using an old version of Oculus Link Enhancer. " +
                    "To continue, download the latest version at";
                updateLinkLabel.Text = "https://github.com/EmirIsOnWin8/Oculus-Enhancer/releases";
                await GoTo(PG_UPDATE);
                return;
            }

            await GoTo(PG_WELCOME);
        }

        static string[] GetAvailableDriveLetters()
        {
            var list = new List<string>();
            try
            {
                foreach (var di in DriveInfo.GetDrives())
                {
                    if (di.IsReady && di.DriveType != DriveType.CDRom)
                    {
                        string letter = di.Name.Substring(0, 1).ToUpperInvariant();
                        if (!list.Contains(letter)) list.Add(letter);
                    }
                }
            }
            catch { }
            if (list.Count == 0) list.Add("C");
            return list.ToArray();
        }

        static string CycleDriveLetter(string current)
        {
            string[] drives = GetAvailableDriveLetters();
            int idx = Array.IndexOf(drives, (current ?? "C").ToUpperInvariant());
            return drives[(idx + 1) % drives.Length];
        }

        void PickDriveViaFolderDialog(ref string driveLetter, Label targetLabel, string folderName, string description)
        {
            string initialRoot = driveLetter.ToUpperInvariant() + @":\";
            using (var dlg = new FolderBrowserDialog
            {
                Description = description,
                SelectedPath = Directory.Exists(initialRoot) ? initialRoot : @"C:\",
                ShowNewFolderButton = true
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    string picked = Path.GetPathRoot(dlg.SelectedPath);
                    if (!string.IsNullOrEmpty(picked) && picked.Length >= 1)
                        driveLetter = picked.Substring(0, 1).ToUpperInvariant();
                    else
                        driveLetter = CycleDriveLetter(driveLetter);
                }
                else
                {
                    driveLetter = CycleDriveLetter(driveLetter);
                }
            }

            if (targetLabel != null)
                targetLabel.Text = string.IsNullOrEmpty(folderName)
                    ? driveLetter + @":\"
                    : driveLetter + @":\" + folderName;
        }

        void StampVersionMark(GradientPanel page)
        {
            var mark = new LeftClickLabel
            {
                Text = "v" + ReleaseInfo.CurrentVersion,
                Font = FontWithWeight(10.5f, OculusWeight.Regular),
                ForeColor = Color.FromArgb(145, 145, 154),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(28, H - 38)
            };
            page.Controls.Add(mark);
            mark.BringToFront();
        }

        void BuildPageUpdateRequired()
        {
            pUpdate = NewPage(new[] { 0f, 1f }, new[] { Color.Black, Color.Black }, 90f, true);
            pUpdate.OverlayAlpha = 255;

            var head = L(pUpdate, "Update Required", HeadFont, HeadColor, 46, 265, 520);
            updateDescLabel = L(pUpdate,
                "Looks like you\u2019re using an old version of Oculus Link Enhancer. To continue, download the latest version at",
                SmallFont, SmallColor, 46, head.Bottom + 14, 460);

            updateLinkLabel = new LinkLabel
            {
                Text = "https://github.com/EmirIsOnWin8/Oculus-Enhancer/releases",
                Font = FontWithWeight(11f, OculusWeight.SemiBold),
                LinkColor = Color.White,
                ActiveLinkColor = Color.FromArgb(210, 210, 215),
                VisitedLinkColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(46, updateDescLabel.Bottom + 4),
                MaximumSize = new Size(460, 0),
                AutoSize = true
            };
            updateLinkLabel.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(latestReleaseUrl) { UseShellExecute = true }); }
                catch { }
            };
            pUpdate.Controls.Add(updateLinkLabel);

            Btn(pUpdate, "Quit", 46, updateLinkLabel.Bottom + 28, (s, e) => Close(), FlatButtonVariant.Primary);
        }

        void BuildPage0()
        {
            p0 = NewPage(new[] { 0f, 1f }, new[] { Color.Black, Color.Black }, 90f, false);
            p0.OverlayAlpha = 255;
            try { splashLogo = Res.LoadImage("OculusLogo.png"); } catch { }
            p0.Paint += (s, e) =>
            {
                e.Graphics.Clear(Color.Black);
                if (splashLogo == null) return;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                int w = 130, h = splashLogo.Height * w / splashLogo.Width;
                e.Graphics.DrawImage(splashLogo, (W - w) / 2, (H - h) / 2, w, h);
            };
        }

        void BuildPage1()
        {
            p1 = NewPage(null, null, 90f, true);
            p1.OverlayAlpha = 0;

            var head = L(p1, "Welcome to Oculus Link Enhancer", HeadFont, HeadColor, 44, 182, 520);

            int y = head.Bottom + 24;
            var body1 = L(p1,
                "First, we'll install Oculus Link Manager to your chosen drive, then you can optionally set up Oculus Home 2.0.",
                SmallFont, SmallColor, 46, y, 420);

            y = body1.Bottom + 18;
            var body2 = L(p1, "Make sure Oculus Link is installed to begin.",
                SmallFont, SmallColor, 46, y, 420);

            y = body2.Bottom + 28;
            Btn(p1, "Continue", 46, y, async (s, e) => await GoTo(PG_INSTALL), FlatButtonVariant.Primary);
        }

        void BuildPageInstall()
        {
            pInstall = NewPage(null, null, 90f, true);
            pInstall.OverlayAlpha = 0;

            var drives = GetAvailableDriveLetters();
            managerDriveLetter = drives.Contains("C") ? "C" : drives[0];
            homeDriveLetter = managerDriveLetter;

            var head = L(pInstall, "Install Oculus Link Manager", FontWithWeight(22.5f, OculusWeight.Regular), HeadColor, 44, 176, 520);

            int y = head.Bottom + 16;
            var descLabel = L(pInstall, "Install Oculus Link Manager to your chosen drive and create a Start Menu shortcut.",
                SmallFont, SmallColor, 46, y, 480);

            y = descLabel.Bottom + 22;
            L(pInstall, "Install location:", FontWithWeight(10.5f, OculusWeight.SemiBold), Color.FromArgb(170, 170, 176), 46, y);

            y += 24;
            mgrDriveValueLabel = L(pInstall, managerDriveLetter + @":\OculusLinkManager",
                FontWithWeight(11f, OculusWeight.Regular), Color.White, 46, y, 480);

            y = mgrDriveValueLabel.Bottom + 24;
            mgrShortcutToggle = new RadioToggle { Location = new Point(46, y), Checked = true };
            pInstall.Controls.Add(mgrShortcutToggle);
            var scLabel = L(pInstall, "Create Start Menu shortcut (Oculus Link Manager)", SmallFont, SmallColor, 80, y + 4);
            scLabel.Cursor = Cursors.Hand;
            scLabel.Click += (s, e) => mgrShortcutToggle.Checked = !mgrShortcutToggle.Checked;

            y += 48;
            var contBtn = Btn(pInstall, "Continue", 46, y, async (s, e) =>
            {
                await GoTo(PG_MANAGER_INSTALL);
                await RunManagerInstall();
            }, FlatButtonVariant.Primary);

            Btn(pInstall, "Change Drive", contBtn.Right + 10, y, (s, e) =>
            {
                PickDriveViaFolderDialog(
                    ref managerDriveLetter,
                    mgrDriveValueLabel,
                    "OculusLinkManager",
                    "Select a drive for OculusLinkManager");
                homeDriveLetter = managerDriveLetter;
            }, FlatButtonVariant.Secondary);
        }

        void BuildPageManagerInstall()
        {
            pManagerInstall = NewPage(null, null, 90f, true);
            pManagerInstall.OverlayAlpha = 0;

            var head = L(pManagerInstall, "Installing Oculus Link Manager", HeadFont, HeadColor, 44, 182, 560);
            mgrStatusLabel = L(pManagerInstall, "Preparing installation...", SmallFont, SmallColor, 46, head.Bottom + 22, 620);

            mgrBar = new ProgressBarLite { Bounds = new Rectangle(46, mgrStatusLabel.Bottom + 18, 520, 9), Value = 0.1 };
            pManagerInstall.Controls.Add(mgrBar);

            mgrPathLabel = L(pManagerInstall, "", SmallFont, SmallColor, 46, mgrBar.Bottom + 14, 620);

            int btnY = mgrPathLabel.Bottom + 32;
            mgrContinueBtn = Btn(pManagerInstall, "Continue", 46, btnY, async (s, e) => await GoTo(PG_INTRO), FlatButtonVariant.Primary);
            mgrContinueBtn.Enabled = false;

            mgrInstallBtn = Btn(pManagerInstall, "Retry", 200, btnY, async (s, e) => await RunManagerInstall(), FlatButtonVariant.Secondary);
            mgrInstallBtn.Visible = false;
        }

        async Task RunManagerInstall()
        {
            mgrContinueBtn.Enabled = false;
            mgrInstallBtn.Visible = false;
            mgrBar.Value = 0.15;
            mgrStatusLabel.Text = "Deploying Oculus Link Manager...";

            string targetDir = ManagerDeployer.InstallDirForDrive(managerDriveLetter + ":");
            bool makeShortcut = mgrShortcutToggle == null || mgrShortcutToggle.Checked;
            mgrPathLabel.Text = "Target: " + targetDir;

            if (mgrCts != null) mgrCts.Dispose();
            mgrCts = CancellationTokenSource.CreateLinkedTokenSource(formCts.Token);

            try
            {
                var progress = new Progress<string>(msg => mgrStatusLabel.Text = msg);
                string exe = await Task.Run(() => ManagerDeployer.Install(targetDir, makeShortcut, progress, mgrCts.Token));

                mgrBar.Value = 1.0;
                mgrStatusLabel.Text = "Oculus Link Manager installed.";
                mgrPathLabel.Text = "Installed to: " + exe;
                mgrContinueBtn.Enabled = true;
            }
            catch (Exception ex)
            {
                mgrBar.Value = 0;
                mgrStatusLabel.Text = "Installation failed: " + ex.Message;
                mgrInstallBtn.Visible = true;
            }
        }

        void BuildPage3()
        {
            pEnd = NewPage(null, null, 0f, true);
            pEnd.OverlayAlpha = 255;
            L(pEnd, "That\u2019s about it..", HeadFont, HeadColor, 24, 190);
            L(pEnd, "Oculus Link Manager v" + ReleaseInfo.CurrentVersion + " is ready.", SmallFont, SmallColor, 28, 238);

            Btn(pEnd, "Launch Manager", W - 270 - 31, H - 34 - 24, (s, e) =>
            {
                string exe = UserSettings.ManagerExe;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); }
                    catch { }
                }
                Close();
            }, FlatButtonVariant.Primary);

            Btn(pEnd, "Quit", W - 98 - 31, H - 34 - 24, (s, e) => Close(), FlatButtonVariant.Compact);
        }

        void Show(int page)
        {
            cur = page;

            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visible = i == page;
                if (pages[i].Visible)
                    pages[i].BringToFront();
            }

            if (page == PG_READY) OnEnterReady();
        }

        GradientPanel NewPage(float[] pos, Color[] col, float angle = 90f, bool chrome = true)
        {
            var p = new GradientPanel { Bounds = new Rectangle(0, 0, W, H), Positions = pos, Colors = col, Angle = angle };
            p.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); } };
            if (chrome)
            {
                var min = new ChromeButton { Location = new Point(W - 92, 0), IsClose = false };
                var cls = new ChromeButton { Location = new Point(W - 46, 0), IsClose = true };
                p.Controls.Add(min);
                p.Controls.Add(cls);
                StampVersionMark(p);
            }
            Controls.Add(p);
            return p;
        }

        Label L(Control parent, string text, Font font, Color color, int x, int y, int maxW = 0)
        {
            var l = new LeftClickLabel
            {
                Text = text,
                Font = font,
                ForeColor = color,
                BackColor = Color.Transparent,
                Location = new Point(x, y),
                AutoSize = true
            };
            if (maxW > 0) l.MaximumSize = new Size(maxW, 0);
            l.PerformLayout();
            parent.Controls.Add(l);
            return l;
        }

        FlatButton Btn(Control parent, string text, int x, int y, EventHandler onClick,
            FlatButtonVariant variant = FlatButtonVariant.Primary)
        {
            var b = new FlatButton { Text = text, Variant = variant, Location = new Point(x, y) };
            b.Click += onClick;
            parent.Controls.Add(b);
            return b;
        }
    }
}
