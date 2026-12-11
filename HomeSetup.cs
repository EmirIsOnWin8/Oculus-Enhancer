using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    public class TransferState
    {
        readonly object gate = new object();
        readonly Stopwatch clock = Stopwatch.StartNew();
        string phase = "";
        long done, total, lastDone, lastMs;
        double speed;
        volatile bool paused;

        public bool IsPaused { get { return paused; } }
        public void SetPaused(bool p) { lock (gate) { paused = p; if (p) speed = 0; } }

        public void WaitIfPaused(CancellationToken ct)
        {
            while (paused)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(100);
            }
        }

        public string Phase { get { lock (gate) { return phase; } } }
        public long Done { get { lock (gate) { return done; } } }
        public long Total { get { lock (gate) { return total; } } }
        public double Speed { get { lock (gate) { return speed; } } }

        public void Begin(string p, long totalBytes, long startDone)
        {
            lock (gate)
            {
                phase = p; total = totalBytes; done = startDone;
                speed = 0; lastDone = startDone; lastMs = clock.ElapsedMilliseconds;
            }
        }

        public void Add(long n)
        {
            lock (gate)
            {
                done += n;
                long ms = clock.ElapsedMilliseconds;
                if (ms - lastMs >= 500)
                {
                    speed = (done - lastDone) * 1000.0 / (ms - lastMs);
                    lastDone = done; lastMs = ms;
                }
            }
        }
    }

    public class PausedException : Exception { }

    public static class Downloader
    {
        static Downloader() { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }

        public static void CheckSpace(string path, long needed)
        {
            string root;
            try { root = Path.GetPathRoot(Path.GetFullPath(path)); } catch (Exception) { return; }
            DriveInfo di;
            try { di = new DriveInfo(root); } catch (ArgumentException) { return; }
            if (di.AvailableFreeSpace < needed + (200L << 20))
                throw new IOException(string.Format("Not enough free space on {0} (about {1:0.0} GB needed).",
                    root, needed / 1073741824.0));
        }

        public static void Download(string[] urls, string dest, string phase, TransferState st, CancellationToken ct)
        {
            Exception last = null;
            foreach (string url in urls)
            {
                while (true)
                {
                    try { DownloadOne(url, dest, phase, st, ct); return; }
                    catch (PausedException) { st.WaitIfPaused(ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { last = ex; break; }
                }
            }
            throw new IOException("Download failed: " + (last != null ? last.Message : "unknown error"));
        }

        static void DownloadOne(string url, string dest, string phase, TransferState st, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            long existing = File.Exists(dest) ? new FileInfo(dest).Length : 0;

            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "OculusDashEnhancer";
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            if (existing > 0) req.AddRange(existing);

            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0)
                {
                    st.Begin(phase, existing, existing);
                    return;
                }
                throw;
            }

            using (resp)
            {
                bool resumed = resp.StatusCode == HttpStatusCode.PartialContent;
                if (!resumed) existing = 0;
                long total = resp.ContentLength > 0 ? resp.ContentLength + existing : 0;
                if (total > 0) CheckSpace(dest, total - existing);
                st.Begin(phase, total, existing);

                using (var rs = resp.GetResponseStream())
                using (var fs = new FileStream(dest, resumed ? FileMode.Append : FileMode.Create,
                                               FileAccess.Write, FileShare.Read, 1 << 16))
                {
                    var buf = new byte[1 << 16];
                    int n;
                    while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buf, 0, n);
                        st.Add(n);
                        if (st.IsPaused) throw new PausedException();
                    }
                }
                if (total > 0 && new FileInfo(dest).Length != total)
                    throw new IOException("Download incomplete.");
            }
        }
    }

    public static class Extractor
    {
        static string Norm(string s) { return s.Replace('\\', '/'); }

        public const string Marker = ".dash-enhancer-incomplete";
        public static bool Incomplete(string dir) { return File.Exists(Path.Combine(dir, Marker)); }

        public static void ExtractWorlds(string zip, string supportDir, TransferState st, CancellationToken ct)
        {
            using (var za = ZipFile.OpenRead(zip))
            {
                string prefix = null;
                foreach (var e in za.Entries)
                {
                    string n = Norm(e.FullName);
                    int i = n.IndexOf("oculus-worlds/", StringComparison.OrdinalIgnoreCase);
                    if (i >= 0 && (i == 0 || n[i - 1] == '/')) { prefix = n.Substring(0, i + "oculus-worlds/".Length); break; }
                }
                if (prefix == null) throw new InvalidDataException("The download doesn't contain an oculus-worlds folder.");
                ExtractEntries(za, prefix, Path.Combine(supportDir, "oculus-worlds"), "Extracting Oculus Home 2.0", st, ct);
            }
        }

        public static void ExtractAll(string zip, string destDir, string phase, TransferState st, CancellationToken ct)
        {
            using (var za = ZipFile.OpenRead(zip))
                ExtractEntries(za, "", destDir, phase, st, ct);
        }

        static void ExtractEntries(ZipArchive za, string prefix, string destDir, string phase, TransferState st, CancellationToken ct)
        {
            string root = Path.GetFullPath(destDir);
            if (!root.EndsWith("\\")) root += "\\";

            long total = 0;
            foreach (var e in za.Entries)
            {
                string n = Norm(e.FullName);
                if (n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !n.EndsWith("/")) total += e.Length;
            }
            Directory.CreateDirectory(root);
            Downloader.CheckSpace(root, total);
            st.Begin(phase, total, 0);
            string marker = Path.Combine(root, Marker);
            File.WriteAllText(marker, "extraction in progress");

            var buf = new byte[1 << 16];
            foreach (var e in za.Entries)
            {
                ct.ThrowIfCancellationRequested();
                st.WaitIfPaused(ct);
                string n = Norm(e.FullName);
                if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string rel = n.Substring(prefix.Length);
                if (rel.Length == 0) continue;

                string path = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;

                if (n.EndsWith("/")) { Directory.CreateDirectory(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path));

                using (var src = e.Open())
                using (var dst = File.Create(path))
                {
                    int k;
                    while ((k = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        st.WaitIfPaused(ct);
                        dst.Write(buf, 0, k);
                        st.Add(k);
                    }
                }
            }
            File.Delete(marker);
        }
    }

    public partial class MainForm
    {
        const int BannerH = 254;
        static readonly float[] PosFlat = { 0f, 1f };
        static readonly Color[] ColFlat = { Hx("#1E1F22"), Hx("#1E1F22") };

        static readonly string[] WorldsUrls =
        {
            "https://dn710109.ca.archive.org/0/items/oculus-worlds/worlds-2021-03-29.zip",
            "https://archive.org/download/oculus-worlds/worlds-2021-03-29.zip"
        };
        static readonly string[] LauncherUrls =
        {
            "https://github.com/memoization/Oculus-Home-Remitted/releases/latest/download/Home2Remitted-x64.zip",
            "https://github.com/memoization/Oculus-Home-Remitted/releases/download/v1.8.0/Home2Remitted-x64.zip"
        };

        GradientPanel pIntro, pDl, pInst;
        Image homeBanner, homeIcon;
        ProgressBarLite dlBar, instBar;
        Label dlPhase, dlStats, dlWait, instPhase, instStats, instWait;
        FlatButton dlContinue, instFinish, dlPause, dlCancel, instPause, instCancel;
        CancellationTokenSource jobCts;
        TransferState jobState;
        bool dlFailed, instFailed;
        DriveSelector instDrive;
        GradientPanel pReady;
        RadioToggle rdyStart, rdyLaunch;
        Label rdyStep2, rdyStep3;
        string installedExe;

        readonly CancellationTokenSource cts = new CancellationTokenSource();
        System.Windows.Forms.Timer uiTimer;
        TransferState curState;
        Label curPhase, curStats;
        ProgressBarLite curBar;

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            cts.Cancel();
            base.OnFormClosing(e);
        }

        string SupportDir()
        {
            string r = dashRoot.TrimEnd('\\', '/');
            DirectoryInfo parent = Directory.GetParent(r);
            return parent != null ? parent.FullName : r;
        }

        string WorldsExe()
        {
            return Path.Combine(SupportDir(), "oculus-worlds", "Home2", "Binaries", "Win64", "Home2-Win64-Shipping.exe");
        }

        static string InstallDir(string drive)
        {
            return drive + "\\Program Files\\Home2Remitted";
        }

        static List<KeyValuePair<string, string>> DriveItems()
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if ((d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.IsReady)
                    {
                        string l = d.Name.Substring(0, 2).ToUpperInvariant();
                        list.Add(new KeyValuePair<string, string>(l, l + "   " + Fmt(d.AvailableFreeSpace) + " free"));
                    }
                }
                catch (Exception) { }
            }
            return list;
        }

        string DefaultDrive(List<KeyValuePair<string, string>> items)
        {
            string want = (dashRoot.Length >= 2 && dashRoot[1] == ':') ? dashRoot.Substring(0, 2).ToUpperInvariant() : "C:";
            foreach (var it in items) if (it.Key == want) return want;
            return items.Count > 0 ? items[0].Key : "C:";
        }

        static void GrantUsersModify(string dir)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                var sec = di.GetAccessControl();
                var sid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
                sec.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.Modify,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                di.SetAccessControl(sec);
            }
            catch (Exception) { }
        }

        static void CreateShortcut(string lnkPath, string target, string description, string args = null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target }); if (!string.IsNullOrEmpty(args)) lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args }); if (!string.IsNullOrEmpty(args)) lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { description });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            }
            catch (Exception) { }
        }

        void LaunchHome(string exe)
        {
            try { Process.Start("explorer.exe", "\"" + exe + "\""); }
            catch (Exception ex)
            {
                MessageBox.Show("Couldn't start Home Remitted:\n" + ex.Message, "Oculus Dash Enhancer",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        static string FindHomeExe(string dir)
        {
            try
            {
                if (!Directory.Exists(dir) || Extractor.Incomplete(dir)) return null;
                return Directory.GetFiles(dir, "Home2Remitted.exe", SearchOption.AllDirectories).FirstOrDefault();
            }
            catch (Exception) { return null; }
        }

        static void TryDelete(string file) { try { if (File.Exists(file)) File.Delete(file); } catch (Exception) { } }

        void BuildHomePages()
        {
            try { homeBanner = Res.LoadImage("HomeBanner.png"); } catch (Exception) { }
            try { homeIcon = Res.LoadImage("HomeIcon.png"); } catch (Exception) { }

            pIntro = NewPage(PosFlat, ColFlat);
            pDl = NewPage(PosFlat, ColFlat);
            pInst = NewPage(PosFlat, ColFlat);
            foreach (var p in new[] { pIntro, pDl, pInst }) p.Paint += PaintBanner;

            Heading(pIntro, "Your own Virtual Home");
            L(pIntro, "Setup Oculus Home 2.0, This is optional.", SmallFont, SmallColor, 22, 318);
            L(pIntro, "Getting Oculus Home 2.0 working was made possible by the Oculus Home Remitted project, created by memoization.",
              SmallFont, SmallColor, 22, 352, 390);
            var link = L(pIntro, "github.com/memoization/Oculus-Home-Remitted", SmallFont, Hx("#0A84FF"), 22, 392);
            link.Cursor = Cursors.Hand;
            link.Click += (s, e) => { try { Process.Start("https://github.com/memoization/Oculus-Home-Remitted"); } catch (Exception) { } };

            Btn(pIntro, "Setup Home", W - 204 - 29, H - 54 - 22, async (s, e) => await StartHomeSetup());
            Btn(pIntro, "No, Thanks", W - 204 - 29 - 204 - 22, H - 54 - 22, async (s, e) => await GoTo(PG_END));

            Heading(pDl, "Download Oculus Home");
            L(pDl, "Downloading the supported Oculus Home 2.0 Build.", SmallFont, SmallColor, 22, 318);
            dlPhase = L(pDl, "Downloading Oculus Home 2.0", SmallFont, SmallColor, 22, 384);
            dlBar = new ProgressBarLite { Bounds = new Rectangle(24, 404, 520, 9) };
            pDl.Controls.Add(dlBar);
            dlStats = L(pDl, "", SmallFont, SmallColor, 22, 420);
            dlWait = L(pDl, "Wait for the Installation to finish", SmallFont, Hx("#B03A2E"), 700, 494);
            dlContinue = Btn(pDl, "Continue", W - 204 - 29, H - 54 - 22, async (s, e) =>
            {
                if (dlFailed) { dlFailed = false; dlContinue.Text = "Continue"; await RunWorlds(); }
                else { await GoTo(PG_INST); await RunLauncher(); }
            });
            dlContinue.Enabled = false;
            dlPause = Btn(pDl, "Pause", W - 204 - 29 - 2 * (204 + 22), H - 54 - 22, (s, e) => TogglePause(dlPause));
            dlCancel = Btn(pDl, "Cancel", W - 204 - 29 - (204 + 22), H - 54 - 22, async (s, e) => await CancelHome());
            dlPause.Visible = dlCancel.Visible = false;

            Heading(pInst, "Install Home Remitted");
            L(pInst, "Downloading the Home Remitted Launcher.", SmallFont, SmallColor, 22, 318);
            instPhase = L(pInst, "Downloading Home Remitted", SmallFont, SmallColor, 22, 384);
            instBar = new ProgressBarLite { Bounds = new Rectangle(24, 404, 520, 9) };
            pInst.Controls.Add(instBar);
            instStats = L(pInst, "", SmallFont, SmallColor, 22, 420);
            instWait = L(pInst, "Wait for the Installation to finish", SmallFont, Hx("#B03A2E"), 700, 494);

            L(pInst, "Install location", SmallFont, SmallColor, 22, 450);
            var drives = DriveItems();
            instDrive = new DriveSelector { Bounds = new Rectangle(24, 474, 76, 34) };
            instDrive.SetItems(drives, DefaultDrive(drives));
            pInst.Controls.Add(instDrive);
            L(pInst, "\\Program Files\\Home2Remitted", SmallFont, SmallColor, 108, 481);

            instFinish = Btn(pInst, "Continue", W - 204 - 29, H - 54 - 22, async (s, e) =>
            {
                if (instFailed) { instFailed = false; instFinish.Text = "Continue"; await RunLauncher(); }
                else await GoTo(PG_READY);
            });
            instFinish.Enabled = false;
            BuildReadyPage();
            instPause = Btn(pInst, "Pause", W - 204 - 29 - 2 * (204 + 22), H - 54 - 22, (s, e) => TogglePause(instPause));
            instCancel = Btn(pInst, "Cancel", W - 204 - 29 - (204 + 22), H - 54 - 22, async (s, e) => await CancelHome());
            instPause.Visible = instCancel.Visible = false;
        }

        void BuildReadyPage()
        {
            pReady = NewPage(PosFlat, ColFlat);
            pReady.Paint += PaintBanner;

            L(pReady, "Get ready to use Home 2.0!", HeadFont, HeadColor, 18, 262);
            L(pReady, "Learn how to get started with Oculus Home 2.0", SmallFont, SmallColor, 22, 318);

            L(pReady, "1. Inside of your Home Remitted App, Click on Set Executable", SmallFont, SmallColor, 22, 352);
            rdyStep2 = L(pReady, "", SmallFont, SmallColor, 22, 374);
            rdyStep3 = L(pReady, "", SmallFont, SmallColor, 22, 396);
            L(pReady, "4. Select the .exe named \u201cHome2-Win64-Shipping.exe\u201d", SmallFont, SmallColor, 22, 418);
            L(pReady, "5. You\u2019re ready to Step Into Oculus Home!", SmallFont, SmallColor, 22, 440);

            rdyStart = ToggleRow(pReady, "Add a Start menu shortcut", 496, true);
            rdyLaunch = ToggleRow(pReady, "Launch Home Remitted when setup finishes", 530, false);

            Btn(pReady, "Finish Setup", W - 204 - 29, H - 54 - 22, async (s, e) => await FinishSetup());
        }

        RadioToggle ToggleRow(GradientPanel p, string text, int y, bool on)
        {
            var t = new RadioToggle { Location = new Point(24, y), Checked = on };
            p.Controls.Add(t);
            var l = L(p, text, SmallFont, SmallColor, 58, y + 4);
            l.Cursor = Cursors.Hand;
            l.Click += (s, e) => { t.Checked = !t.Checked; };
            return t;
        }

        void OnEnterReady()
        {
            if (rdyStep2 == null) return;
            string support = SupportDir().TrimEnd('\\') + "\\";
            rdyStep2.Text = "2. Navigate to your \u201coculus-worlds\u201d folder at \u201c" + support + "\u201d";
            rdyStep3.Text = "3. Navigate to \u201c" + support + "oculus-worlds\\Home2\\Binaries\\Win64\\\u201d";
        }

        async Task FinishSetup()
        {
            string exe = installedExe ?? UserSettings.HomeExe;
            bool start = rdyStart.Checked, launch = rdyLaunch.Checked;
            string note = null;

            if (start && exe != null && File.Exists(exe))
            {
                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Oculus Home Remitted.lnk");
                CreateShortcut(lnk, exe, "Oculus Home Remitted");
                if (!File.Exists(lnk))
                    note = "The Start menu shortcut couldn't be created. You can still start Home Remitted from:\n" + exe;
            }

            await GoTo(PG_END);
            if (note != null)
                MessageBox.Show(note, "Oculus Dash Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (launch && exe != null) LaunchHome(exe);
        }

        void TogglePause(FlatButton btn)
        {
            var st = jobState;
            if (st == null) return;
            bool p = !st.IsPaused;
            st.SetPaused(p);
            btn.Text = p ? "Resume" : "Pause";
            UpdateProgress();
        }

        async Task CancelHome()
        {
            if (MessageBox.Show("Cancel the Oculus Home 2.0 setup?\n\nWhat has already been downloaded is kept, so you can resume later.",
                    "Oculus Dash Enhancer", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (jobCts != null) jobCts.Cancel();
            await GoTo(PG_END);
        }

        void BeginJob(FlatButton pause, FlatButton cancel)
        {
            jobCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            pause.Text = "Pause";
            pause.Visible = cancel.Visible = true;
        }

        static void EndJob(FlatButton pause, FlatButton cancel, bool failed)
        {
            pause.Visible = false;
            cancel.Visible = failed;
        }

        Label Heading(GradientPanel p, string text)
        {
            var h = L(p, text, HeadFont, HeadColor, 18, 262);
            if (homeIcon != null)
            {
                int ih = 30, iw = Math.Max(1, homeIcon.Width * ih / homeIcon.Height);
                p.Controls.Add(new IconBox
                {
                    Image = homeIcon,
                    Bounds = new Rectangle(h.Right + 4, h.Top + (h.Height - ih) / 2, iw, ih)
                });
            }
            return h;
        }

        void PaintBanner(object sender, PaintEventArgs e)
        {
            if (homeBanner == null) return;
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Max((float)W / homeBanner.Width, (float)BannerH / homeBanner.Height);
            float sw = W / scale, sh = BannerH / scale;
            var src = new RectangleF((homeBanner.Width - sw) / 2f, (homeBanner.Height - sh) / 2f, sw, sh);
            g.DrawImage(homeBanner, new RectangleF(0, 0, W, BannerH), src, GraphicsUnit.Pixel);
        }

        static string Fmt(long bytes)
        {
            double gb = bytes / 1073741824.0;
            if (gb >= 1) return gb.ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        void Bind(TransferState st, Label phase, ProgressBarLite bar, Label stats)
        {
            jobState = st; curState = st; curPhase = phase; curBar = bar; curStats = stats;
            if (uiTimer == null)
            {
                uiTimer = new System.Windows.Forms.Timer { Interval = 250 };
                uiTimer.Tick += (s, e) => UpdateProgress();
            }
            uiTimer.Start();
        }

        void UpdateProgress()
        {
            if (curState == null) return;
            long t = curState.Total, d = curState.Done;
            curPhase.Text = curState.Phase;
            curBar.Value = t > 0 ? (double)d / t : 0;
            string s = t > 0 ? Fmt(d) + " / " + Fmt(t) : Fmt(d);
            double sp = curState.Speed;
            if (curState.IsPaused) s += "   Paused";
            else if (sp > 0) s += "   " + Fmt((long)sp) + "/s";
            curStats.Text = s;
        }

        void SetWait(Label l, bool on)
        {
            l.Visible = on;
            l.Left = W - 31 - l.Width;
        }

        async Task StartHomeSetup()
        {
            await GoTo(PG_DL);
            await RunWorlds();
        }

        async Task RunWorlds()
        {
            dlContinue.Enabled = false;
            dlBar.Value = 0; dlStats.Text = "";
            SetWait(dlWait, true);
            BeginJob(dlPause, dlCancel);
            var token = jobCts.Token;
            try
            {
                if (File.Exists(WorldsExe()) && !Extractor.Incomplete(Path.Combine(SupportDir(), "oculus-worlds")))
                {
                    dlPhase.Text = "Oculus Home 2.0 is already installed.";
                    dlBar.Value = 1;
                }
                else
                {
                    string zip = Path.Combine(Path.GetTempPath(), "OculusDashEnhancer", "worlds-2021-03-29.zip");
                    string support = SupportDir();
                    var st = new TransferState();
                    Bind(st, dlPhase, dlBar, dlStats);
                    try
                    {
                        await Task.Run(() =>
                        {
                            Downloader.Download(WorldsUrls, zip, "Downloading Oculus Home 2.0", st, token);
                            Extractor.ExtractWorlds(zip, support, st, token);
                        });
                    }
                    catch (InvalidDataException) { TryDelete(zip); throw; }
                    finally { UpdateProgress(); uiTimer.Stop(); }

                    TryDelete(zip);
                    dlPhase.Text = "Oculus Home 2.0 installed";
                    dlBar.Value = 1;
                }
                SetWait(dlWait, false);
                EndJob(dlPause, dlCancel, false);
                dlContinue.Text = "Continue";
                dlContinue.Enabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                dlFailed = true;
                dlPhase.Text = "Something went wrong";
                SetWait(dlWait, false);
                EndJob(dlPause, dlCancel, true);
                dlContinue.Text = "Retry";
                dlContinue.Enabled = true;
                MessageBox.Show("Couldn't set up Oculus Home 2.0:\n" + ex.Message + "\n\nPress Retry to try again (downloads resume where they stopped).",
                    "Oculus Dash Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        async Task RunLauncher()
        {
            instFinish.Enabled = false;
            instBar.Value = 0; instStats.Text = "";
            SetWait(instWait, true);
            BeginJob(instPause, instCancel);
            var token = jobCts.Token;
            try
            {
                string exe = null;
                string saved = UserSettings.HomeExe;
                if (!string.IsNullOrEmpty(saved) && File.Exists(saved) && !Extractor.Incomplete(Path.GetDirectoryName(saved))) exe = saved;
                if (exe == null) exe = FindHomeExe(InstallDir(instDrive.Selected));

                if (exe != null)
                {
                    instPhase.Text = "Home Remitted is already installed.";
                    instBar.Value = 1;
                    instDrive.Enabled = false;
                }
                else
                {
                    string zip = Path.Combine(Path.GetTempPath(), "OculusDashEnhancer", "Home2Remitted-x64.zip");
                    string dest = null;
                    var st = new TransferState();
                    Bind(st, instPhase, instBar, instStats);
                    try
                    {
                        await Task.Run(() =>
                        {
                            Downloader.Download(LauncherUrls, zip, "Downloading Home Remitted", st, token);

                            Invoke((Action)(() => { instDrive.Enabled = false; dest = InstallDir(instDrive.Selected); }));
                            Directory.CreateDirectory(dest);
                            GrantUsersModify(dest);
                            Extractor.ExtractAll(zip, dest, "Extracting Home Remitted", st, token);
                        });
                    }
                    catch (InvalidDataException) { TryDelete(zip); throw; }
                    finally { UpdateProgress(); uiTimer.Stop(); }

                    TryDelete(zip);
                    exe = FindHomeExe(dest);
                    if (exe == null) throw new FileNotFoundException("Home2Remitted.exe wasn't found after extracting.");
                    instPhase.Text = "Home Remitted installed";
                    instBar.Value = 1;
                }
                installedExe = exe;
                UserSettings.HomeExe = exe;
                SetWait(instWait, false);
                EndJob(instPause, instCancel, false);
                instFinish.Text = "Continue";
                instFinish.Enabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                instFailed = true;
                instPhase.Text = "Something went wrong";
                instDrive.Enabled = true;
                SetWait(instWait, false);
                EndJob(instPause, instCancel, true);
                instFinish.Text = "Retry";
                instFinish.Enabled = true;
                MessageBox.Show("Couldn't install Home Remitted:\n" + ex.Message + "\n\nPress Retry to try again.",
                    "Oculus Dash Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}