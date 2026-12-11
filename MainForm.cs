using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    public partial class MainForm : Form
    {
        static readonly Color HeadColor = ColorTranslator.FromHtml("#ABBAC0");
        static readonly Color SmallColor = ColorTranslator.FromHtml("#868686");
        static readonly Font HeadFont = new Font("Segoe UI", 22f, FontStyle.Bold);
        static readonly Font SmallFont = new Font("Segoe UI", 10f, FontStyle.Regular);

        const int W = 1040, H = 590;

        static readonly float[] Pos12 = { 0f, 1f };
        static readonly Color[] Col12 = { Hx("#323436"), Hx("#1C1E20") };
        static readonly float[] Pos3 = { 0f, 0.44f, 0.81f, 1f };
        static readonly Color[] Col3 = { Hx("#1D1E20"), Hx("#1D1E20"), Hx("#222326"), Hx("#222326") };
        static Color Hx(string hex) { return ColorTranslator.FromHtml(hex); }

        static readonly string[] TileNames = { "Black-Dotted", "White-Dotted", "White-Grid", "Black-Grid" };

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.Style |= 0x20000; return cp; }
        }

        GradientPanel p0, p1, p2, pEnd;
        const int PG_SPLASH = 0, PG_WELCOME = 1, PG_CUSTOM = 2, PG_INTRO = 3, PG_DL = 4, PG_INST = 5, PG_READY = 6, PG_END = 7;
        GradientPanel[] pages;
        int cur;
        FadeOverlay overlay;
        Image splashLogo;
        string dashRoot = @"C:\Program Files\Oculus\Support\oculus-dash";
        Label pathLabel;
        FolderIcon folder;
        GridTile[] tiles = new GridTile[4];
        ColorDot dot;
        Color fog = Hx("#66B5A0");
        RadioToggle logoBox, iconsBox, gradBox, homeBox, friendsBox;

        public MainForm()
        {
            Text = "Oculus Dash Enhancer";
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(W, H);
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;

            BuildPage0(); BuildPage1(); BuildPage2(); BuildHomePages(); BuildPage3();
            pages = new[] { p0, p1, p2, pIntro, pDl, pInst, pReady, pEnd };

            overlay = new FadeOverlay { Bounds = new Rectangle(0, 0, W, H) };
            Controls.Add(overlay);
            overlay.BringToFront();

            Show(0);
        }

        bool busy;

        Bitmap Snap(Control c)
        {
            var b = new Bitmap(W, H);
            c.DrawToBitmap(b, new Rectangle(0, 0, W, H));
            return b;
        }

        async Task FadeOverlay(float from, float to, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                overlay.Alpha = from + (to - from) * (float)sw.ElapsedMilliseconds / ms;
                await Task.Delay(8);
            }
            overlay.Alpha = to;
        }

        async Task GoTo(int page)
        {
            if (busy || page == cur) return;
            busy = true;

            var oldShot = Snap(pages[cur]);
            overlay.SetImage(oldShot, 1f);
            overlay.Visible = true;
            overlay.BringToFront();
            await FadeOverlay(1f, 0f, 320);

            Show(page);
            var newShot = Snap(pages[page]);
            overlay.SetImage(newShot, 0f);
            await FadeOverlay(0f, 1f, 320);

            overlay.Visible = false;
            overlay.SetImage(null, 0f);
            oldShot.Dispose(); newShot.Dispose();
            busy = false;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var shot = Snap(p0);
            overlay.SetImage(shot, 0f);
            await FadeOverlay(0f, 1f, 500);
            await Task.Delay(1000);
            await GoTo(1);
            shot.Dispose();
            CheckAssets();
        }

        void CheckAssets()
        {
            var need = new System.Collections.Generic.List<string>
            {
                "OculusLogo.png", "RiftS.png", "vrBelt_dash_infinity_color.png", "HomeBanner.png", "HomeIcon.png",
                "bundle-gradient-old.txt", "bundle-gradient-new.txt", "bundle-home-old.txt", "bundle-home-new.txt",
                "bundle-friends-people-old.txt", "bundle-friends-people-new.txt",
                "bundle-friends-height-old.txt", "bundle-friends-height-new.txt"
            };
            foreach (var n in TileNames) { need.Add(n + ".png"); need.Add(n + ".dds"); }
            var missing = need.FindAll(f => !Res.Exists(f));
            if (missing.Count == 0) return;
            MessageBox.Show("These files aren't built into the app:\n\n  " + string.Join("\n  ", missing) +
                "\n\nIn Solution Explorer select every file in the Assets folder, press F4, set Build Action to " +
                "Embedded Resource, then rebuild.\nAlso check the file names match exactly.",
                "Oculus Dash Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        GradientPanel NewPage(float[] pos, Color[] cols, float angle = 90f, bool chrome = true)
        {
            var p = new GradientPanel { Positions = pos, Colors = cols, Angle = angle, Bounds = new Rectangle(0, 0, W, H), BackColor = cols[1] };
            Controls.Add(p);

            // drag the window by its background
            p.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
            };

            // minimize + close
            if (chrome)
            {
                p.Controls.Add(new ChromeButton { Location = new Point(W - 92, 0) });
                p.Controls.Add(new ChromeButton { Location = new Point(W - 46, 0), IsClose = true });
            }
            return p;
        }

        Label L(Control parent, string text, Font f, Color c, int x, int y, int maxW = 0)
        {
            var l = new Label { Text = text, Font = f, ForeColor = c, BackColor = Color.Transparent, AutoSize = true, Location = new Point(x, y) };
            if (maxW > 0) l.MaximumSize = new Size(maxW, 0);
            parent.Controls.Add(l);
            return l;
        }

        FlatButton Btn(Control parent, string text, int x, int y, EventHandler click)
        {
            var b = new FlatButton { Text = text, Bounds = new Rectangle(x, y, 204, 54) };
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        void Show(int page)
        {
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == page;
            cur = page;
            if (page == PG_READY) OnEnterReady();
        }

        void BuildPage0()
        {
            p0 = NewPage(new[] { 0f, 1f }, new[] { Color.Black, Color.Black }, 90f, false);
            try { splashLogo = Res.LoadImage("OculusLogo.png"); } catch { }
            p0.Paint += (s, e) =>
            {
                if (splashLogo == null) return;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                int w = 170, h = splashLogo.Height * w / splashLogo.Width;
                e.Graphics.DrawImage(splashLogo, (W - w) / 2, (H - h) / 2, w, h);
            };
        }

        void BuildPage1()
        {
            p1 = NewPage(Pos12, Col12);
            p1.Paint += (s, e) =>
            {
                try
                {
                    using (var logo = Res.LoadImage("OculusLogo.png"))
                    {
                        int w = 100, h = logo.Height * w / logo.Width;
                        e.Graphics.DrawImage(logo, 48, 145, w, h);
                    }
                }
                catch { }
                using (var pen = new Pen(SmallColor)) e.Graphics.DrawLine(pen, 48, 242, 493, 242);
            };

            L(p1, "Welcome to Oculus Link Enhancer", HeadFont, HeadColor, 44, 248);
            pathLabel = L(p1, dashRoot.Replace('\\', '/'), SmallFont, SmallColor, 48, 298);
            folder = new FolderIcon();
            p1.Controls.Add(folder);
            PlaceFolder();
            folder.Click += (s, e) => PickFolder();
            pathLabel.Click += (s, e) => PickFolder();

            L(p1, "First, you'll personalize your Oculus Experience. Then You'll launch the Oculus Software and enjoy your better Oculus Dash Experience",
              SmallFont, SmallColor, 48, 336, 400);
            L(p1, "Make sure that Oculus/Meta Horizon Link is installed to begin.", SmallFont, SmallColor, 48, 412, 400);

            Btn(p1, "Get Started", W - 204 - 28, H - 54 - 24, async (s, e) =>
            {
                if (!DashPatcher.IsValidRoot(dashRoot))
                {
                    MessageBox.Show("That doesn't look like the oculus-dash folder (dash\\assets\\raw\\textures not found).\nClick the folder icon to pick it.",
                        "Oculus Dash Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                await GoTo(2);
            });
        }

        void PlaceFolder() { folder.Location = new Point(pathLabel.Right + 6, pathLabel.Top + 3); }

        void PickFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Select the oculus-dash folder", SelectedPath = dashRoot })
            {
                if (d.ShowDialog() != DialogResult.OK) return;
                dashRoot = d.SelectedPath;
                pathLabel.Text = dashRoot.Replace('\\', '/');
                PlaceFolder();
            }
        }

        void BuildPage2()
        {
            p2 = NewPage(Pos12, Col12);
            L(p2, "Customize Your Oculus Dash", HeadFont, HeadColor, 24, 190);
            L(p2, "Customize your Oculus Dash Surroundings and Experience!", SmallFont, SmallColor, 28, 238);
            L(p2, "Grid Color/Layout", SmallFont, SmallColor, 28, 278);

            for (int i = 0; i < 4; i++)
            {
                var t = new GridTile { Bounds = new Rectangle(32 + i * 117, 301, 98, 98), Tag = i };
                try { t.Preview = Res.LoadImage(TileNames[i] + ".png"); } catch { }
                t.Selected = i == 0;
                t.Click += (s, e) =>
                {
                    var me = (GridTile)s;
                    bool was = me.Selected;
                    foreach (var o in tiles) o.Selected = false;
                    me.Selected = !was;      
                };
                tiles[i] = t;
                p2.Controls.Add(t);
            }

            L(p2, "Fog Color", SmallFont, SmallColor, 28, 413);
            var pick = Btn(p2, "Pick Color", 32, 441, (s, e) =>
            {
                using (var d = new ColorDialog { Color = fog, FullOpen = true })
                    if (d.ShowDialog() == DialogResult.OK) { fog = d.Color; dot.Fill = fog; dot.Invalidate(); }
            });
            dot = new ColorDot { Fill = fog, Bounds = new Rectangle(249, 441, 54, 54) };
            p2.Controls.Add(dot);

            L(p2, "Options", SmallFont, SmallColor, 540, 278);
            logoBox = AddOption("Restore Oculus Logo on the Dash Bar", 302, true);
            iconsBox = AddOption("Restore Legacy Dash Icons", 340, false);
            gradBox = AddOption("Restore Legacy Gradient", 378, false);
            homeBox = AddOption("Restore Home Button (Decoration)", 416, false);
            friendsBox = AddOption("Restore Social Tabs (WIP)", 454, false);

            Btn(p2, "Continue", W - 204 - 31, H - 54 - 20, (s, e) => ApplyAll());
        }

        RadioToggle AddOption(string text, int y, bool on)
        {
            var t = new RadioToggle { Location = new Point(540, y), Checked = on };
            p2.Controls.Add(t);
            var l = L(p2, text, SmallFont, SmallColor, 574, y + 4);
            l.Cursor = Cursors.Hand;
            l.Click += (s, e) => { t.Checked = !t.Checked; };
            return t;
        }

        async void ApplyAll()
        {
            string grid = null;
            for (int i = 0; i < 4; i++) if (tiles[i].Selected) grid = TileNames[i];
            try
            {
                string warning = DashPatcher.Apply(dashRoot, grid, logoBox.Checked, iconsBox.Checked,
                                                   gradBox.Checked, homeBox.Checked, friendsBox.Checked, fog);

                try
                {
                    string stale = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Oculus Dash Home Bridge.lnk");
                    if (File.Exists(stale)) File.Delete(stale);
                }
                catch (Exception) { }

                await GoTo(PG_INTRO);
                if (warning != null)
                    MessageBox.Show(warning, "Oculus Link Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Couldn't apply changes:\n" + ex.Message +
                    "\n\nClose the Oculus app/Dash first and make sure this installer is running as administrator.",
                    "Oculus Link Enhancer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        void BuildPage3()
        {
            pEnd = NewPage(Pos3, Col3, 0f);   
            pEnd.Paint += (s, e) =>
            {
                try
                {
                    using (var rift = Res.LoadImage("RiftS.png"))
                    {
                        int h = Math.Min(rift.Height, 270), w = rift.Width * h / rift.Height;
                        e.Graphics.DrawImage(rift, 0, H - h, w, h);
                    }
                }
                catch { }
            };
            L(pEnd, "That\u2019s about it..", HeadFont, HeadColor, 24, 190);
            L(pEnd, "Have fun with your Customized Dash!", SmallFont, SmallColor, 28, 238);
            Btn(pEnd, "Quit", W - 204 - 31, H - 54 - 24, (s, e) => Close());
        }

    }
}