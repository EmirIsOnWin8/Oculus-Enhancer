using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using OculusDashEnhancer.Core;

namespace OculusDashEnhancer.Manager
{
    public partial class ManagerForm : Form
    {
        const int TopBarHeight = 52;
        const int SidebarWidth = 200;
        const int DrawerWidth = 320;
        const int ResizeBorder = 6;
        const string CurrentVersion = "PRE 1.1";
        const string SetupVersion = "v2.0.3";

        const int WM_NCHITTEST = 0x0084;
        const int HTCLIENT = 1;
        const int HTCAPTION = 2;
        const int HTLEFT = 10;
        const int HTRIGHT = 11;
        const int HTTOP = 12;
        const int HTTOPLEFT = 13;
        const int HTTOPRIGHT = 14;
        const int HTBOTTOM = 15;
        const int HTBOTTOMLEFT = 16;
        const int HTBOTTOMRIGHT = 17;

        static readonly string[] TileNames = { "Black-Dotted", "Black-Grid", "White-Dotted", "White-Grid" };

        enum ChromeGlyph
        {
            Minimize,
            Maximize,
            Close
        }

        readonly GitHubUpdateService updateService = new GitHubUpdateService();
        readonly Panel topBar = new Panel { Dock = DockStyle.Top, Height = TopBarHeight, BackColor = Color.FromArgb(20, 22, 26) };
        readonly Panel topBorder = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(36, 39, 46) };
        readonly Panel contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        readonly Panel dashTabView = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        readonly Panel homeTabView = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

        readonly Panel onboardingHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false };
        readonly Panel welcomeStepPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        readonly Panel directoryStepPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false };

        readonly Panel scrim = new Panel { BackColor = Color.FromArgb(110, 0, 0, 0), Visible = false };
        readonly Panel drawer = new Panel { BackColor = Color.FromArgb(24, 26, 31), Visible = false };
        readonly Timer slideTimer = new Timer { Interval = 15 };

        readonly List<PrivateFontCollection> fontCollections = new List<PrivateFontCollection>();
        readonly List<IntPtr> fontBuffers = new List<IntPtr>();
        readonly List<Action> buttonCleanupActions = new List<Action>();
        readonly Dictionary<string, Image> gridPreviews = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        readonly List<Panel> gridTiles = new List<Panel>();

        FontFamily oculusRegularFamily, oculusBoldFamily;
        Font fontNav, fontTitle, fontSectionTitle, fontBody, fontBold, fontDrawerTitle, fontCaption, fontHero, fontSubHero;
        Image notifNormalImg, notifIncomingImg, settingsImg;

        Button dashTabBtn, homeTabBtn;
        Button boltBtn, settingsBtn, minBtn, maxBtn, closeBtn;
        Button openReleaseBtn;
        Label drawerStatusLabel, drawerDetailLabel;

        // Dash sidebar + section views
        Panel dashSidebar, dashRightHost;
        Panel dashGridSection, dashOptionsSection, dashDirSection;
        readonly List<Button> dashNavButtons = new List<Button>();
        Panel dashNavIndicator;
        int activeDashSection;

        // Home tab controls
        HomePhotoAlbumPanel homeAlbumPanel;
        Label homeAlbumPathLabel;
        ComboBox homeShapeCombo;
        string homeCameraFolder;

        string homeWorldsFolder;
        string homeRemittedFolder;
        bool homeWorldsManualOverride;
        bool homeRemittedManualOverride;
        TextBox homeWorldsPathBox;
        TextBox homeRemittedPathBox;
        Label homeWorldsStatusLabel;
        Label homeRemittedStatusLabel;
        Label homeLaunchStatusLabel;

        Label dashStatusLabel, dashTargetCaption, settingsDirValueLabel, optionsStatusLabel;
        Label setupDirValueLabel;
        Panel welcomeCenterBox, dirCenterBox;
        Panel fogColorDot;
        Label betaBadge;

        bool drawerOpen;
        bool onboardingActive;

        // Patch configuration state
        string oculusInstallRoot = @"C:\Program Files\Oculus";
        string selectedGridName = "Black-Dotted";
        Color fogColor = ColorTranslator.FromHtml("#66B5A0");
        bool optOculusLogo = true;
        bool optClassicIcons = false;
        bool optLegacyGradient = false;
        bool optMuteAmbience = false;
        bool optHomeButton = false;
        bool optFriendsSearch = false;

        string releasesUrl = "https://github.com/EmirIsOnWin8/Oculus-Enhancer/releases";

        static string ConfigPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OculusLinkManager",
            "manager.cfg");

        public ManagerForm()
        {
            Text = "Oculus Link Manager";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(820, 560);
            ClientSize = new Size(1060, 700);
            BackColor = Color.White;
            DoubleBuffered = true;

            EnableDoubleBuffering(topBar, contentHost, dashTabView, homeTabView, onboardingHost, welcomeStepPanel, directoryStepPanel, drawer, scrim);

            LoadConfig();
            LoadEmbeddedAssets();
            BuildTopBar();
            BuildDashTab();
            BuildHomeTab();
            BuildOnboarding();
            BuildNotificationDrawer();
            BuildBetaBadge();

            contentHost.Controls.Add(homeTabView);
            contentHost.Controls.Add(dashTabView);
            contentHost.Controls.Add(onboardingHost);

            Controls.Add(betaBadge);
            Controls.Add(drawer);
            Controls.Add(scrim);
            Controls.Add(contentHost);
            Controls.Add(topBar);

            topBar.SendToBack();
            scrim.BringToFront();
            drawer.BringToFront();
            betaBadge.BringToFront();

            slideTimer.Tick += OnSlideTick;
            Resize += (s, e) =>
            {
                InvalidateChromeButtons();
                LayoutTopBarRightControls();
                CenterOnboardingBoxes();
                LayoutOverlay();
                PositionBetaBadge();
            };
            Shown += async (s, e) => await RefreshUpdatesAsync();
            FormClosed += (s, e) => CleanupResources();

            if (!onboardingActive)
                SelectTab(isDash: true);
            else
                ShowOnboarding();

            LayoutTopBarRightControls();
            CenterOnboardingBoxes();
            LayoutOverlay();
            PositionBetaBadge();
        }

        PatchOptions BuildPatchOptions(string gridOverride, bool restoreDefaults)
        {
            string dashRoot = ResolveOculusDashRoot(oculusInstallRoot);
            string resolvedGrid = restoreDefaults ? null : gridOverride;
            string fogHex = restoreDefaults ? "#000000" : ColorTranslator.ToHtml(fogColor);

            var options = new PatchOptions();

            SetMemberIfExists(options, "OculusRoot", dashRoot);
            SetMemberIfExists(options, "OculusDashRoot", dashRoot);
            SetMemberIfExists(options, "DashRoot", dashRoot);
            SetMemberIfExists(options, "GridPreset", resolvedGrid);
            SetMemberIfExists(options, "GridName", resolvedGrid);
            SetMemberIfExists(options, "GridPresetIndex", GridPresetIndexFromName(resolvedGrid));
            SetMemberIfExists(options, "FogColorHex", fogHex);
            SetMemberIfExists(options, "FogColor", restoreDefaults ? Color.Black : fogColor);
            SetMemberIfExists(options, "RestoreOculusLogo", !restoreDefaults && optOculusLogo);
            SetMemberIfExists(options, "OculusLogo", !restoreDefaults && optOculusLogo);
            SetMemberIfExists(options, "RestoreClassicIcons", !restoreDefaults && optClassicIcons);
            SetMemberIfExists(options, "ClassicIcons", !restoreDefaults && optClassicIcons);
            SetMemberIfExists(options, "RestoreLegacyGradient", !restoreDefaults && optLegacyGradient);
            SetMemberIfExists(options, "LegacyGradient", !restoreDefaults && optLegacyGradient);
            SetMemberIfExists(options, "MuteDashAmbience", !restoreDefaults && optMuteAmbience);
            SetMemberIfExists(options, "MuteAmbience", !restoreDefaults && optMuteAmbience);
            SetMemberIfExists(options, "RestoreHomeButton", !restoreDefaults && optHomeButton);
            SetMemberIfExists(options, "HomeButton", !restoreDefaults && optHomeButton);
            SetMemberIfExists(options, "RestoreFriendsSearch", !restoreDefaults && optFriendsSearch);
            SetMemberIfExists(options, "FriendsSearch", !restoreDefaults && optFriendsSearch);

            return options;
        }

        static int GridPresetIndexFromName(string gridName)
        {
            if (string.IsNullOrWhiteSpace(gridName)) return 0;
            int idx = Array.FindIndex(TileNames, t => string.Equals(t, gridName, StringComparison.OrdinalIgnoreCase));
            return idx >= 0 ? idx : 0;
        }

        static void SetMemberIfExists(object target, string name, object value)
        {
            if (target == null) return;
            Type t = target.GetType();

            PropertyInfo prop = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanWrite)
            {
                object converted = ConvertForMember(value, prop.PropertyType);
                if (converted != null || !prop.PropertyType.IsValueType || Nullable.GetUnderlyingType(prop.PropertyType) != null)
                {
                    prop.SetValue(target, converted, null);
                    return;
                }
            }

            FieldInfo field = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null)
            {
                object converted = ConvertForMember(value, field.FieldType);
                if (converted != null || !field.FieldType.IsValueType || Nullable.GetUnderlyingType(field.FieldType) != null)
                    field.SetValue(target, converted);
            }
        }

        static object ConvertForMember(object value, Type targetType)
        {
            if (value == null) return null;
            Type nonNull = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (nonNull.IsInstanceOfType(value)) return value;
            try { return Convert.ChangeType(value, nonNull); }
            catch { return null; }
        }

        static object InvokePatcherMethod(string dashRoot, PatchOptions options, bool restore)
        {
            Type patcherType = typeof(DashPatcher);
            string[] candidateNames = restore
                ? new[] { "Restore", "RestoreAll", "Revert", "Apply" }
                : new[] { "Apply", "ApplyAll", "Patch" };

            object instance = null;

            foreach (string methodName in candidateNames)
            {
                MethodInfo[] methods = patcherType.GetMethods(
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
                    .Where(m => string.Equals(m.Name, methodName, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                foreach (MethodInfo method in methods)
                {
                    ParameterInfo[] ps = method.GetParameters();
                    object[] args = null;

                    if (ps.Length == 1 && ps[0].ParameterType.IsInstanceOfType(options))
                    {
                        args = new object[] { options };
                    }
                    else if (ps.Length == 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType.IsInstanceOfType(options))
                    {
                        args = new object[] { dashRoot, options };
                    }
                    else if (ps.Length == 2 && ps[0].ParameterType.IsInstanceOfType(options) && ps[1].ParameterType == typeof(bool))
                    {
                        args = new object[] { options, restore };
                    }
                    else if (ps.Length == 0 && restore)
                    {
                        args = Array.Empty<object>();
                    }

                    if (args == null) continue;

                    if (!method.IsStatic && instance == null)
                        instance = Activator.CreateInstance(patcherType);

                    return method.Invoke(method.IsStatic ? null : instance, args);
                }
            }

            throw new MissingMethodException(
                "DashPatcher does not expose a compatible Apply/Restore overload for PatchOptions.");
        }

        static void ExtractResultStatus(object result, out bool success, out string message)
        {
            success = true;
            message = null;
            if (result == null) return;

            if (result is bool b)
            {
                success = b;
                return;
            }

            if (result is string s)
            {
                message = s;
                return;
            }

            Type t = result.GetType();
            PropertyInfo okProp = t.GetProperty("Success") ?? t.GetProperty("IsSuccess") ?? t.GetProperty("Ok");
            if (okProp != null && okProp.PropertyType == typeof(bool))
                success = (bool)okProp.GetValue(result, null);

            PropertyInfo msgProp = t.GetProperty("Message") ?? t.GetProperty("Warning") ?? t.GetProperty("Error");
            if (msgProp != null)
                message = msgProp.GetValue(result, null) as string;
        }

        void RunApplyAllPatches(Label statusTarget)
        {
            string dashRoot = ResolveOculusDashRoot(oculusInstallRoot);
            if (dashTargetCaption != null)
                dashTargetCaption.Text = "Target: " + dashRoot;

            try
            {
                PatchOptions options = BuildPatchOptions(selectedGridName, restoreDefaults: false);
                object result = InvokePatcherMethod(dashRoot, options, restore: false);
                ExtractResultStatus(result, out bool ok, out string msg);

                SaveConfig();

                if (statusTarget != null)
                {
                    statusTarget.ForeColor = ok ? Color.FromArgb(30, 120, 60) : Color.FromArgb(180, 95, 20);
                    statusTarget.Text = !string.IsNullOrWhiteSpace(msg)
                        ? msg
                        : "Applied all Dash patches successfully.";
                }
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                if (statusTarget != null)
                {
                    statusTarget.ForeColor = Color.FromArgb(196, 43, 28);
                    statusTarget.Text = "Error: " + tie.InnerException.Message;
                }
            }
            catch (Exception ex)
            {
                if (statusTarget != null)
                {
                    statusTarget.ForeColor = Color.FromArgb(196, 43, 28);
                    statusTarget.Text = "Error: " + ex.Message;
                }
            }
        }

        void RunRestoreAllPatches(Label statusTarget)
        {
            string dashRoot = ResolveOculusDashRoot(oculusInstallRoot);
            try
            {
                PatchOptions options = BuildPatchOptions(null, restoreDefaults: true);
                InvokePatcherMethod(dashRoot, options, restore: true);

                if (statusTarget != null)
                {
                    statusTarget.ForeColor = Color.FromArgb(125, 130, 140);
                    statusTarget.Text = "Restored original Oculus Dash files from .orig backups.";
                }
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                if (statusTarget != null)
                {
                    statusTarget.ForeColor = Color.FromArgb(196, 43, 28);
                    statusTarget.Text = "Restore error: " + tie.InnerException.Message;
                }
            }
            catch (Exception ex)
            {
                if (statusTarget != null)
                {
                    statusTarget.ForeColor = Color.FromArgb(196, 43, 28);
                    statusTarget.Text = "Restore error: " + ex.Message;
                }
            }
        }

        void BuildBetaBadge()
        {
            betaBadge = new Label
            {
                Text = CurrentVersion,
                Font = new Font(fontCaption.FontFamily, 8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(145, 150, 158),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(64, 22),
                TextAlign = ContentAlignment.MiddleCenter
            };
        }

        void PositionBetaBadge()
        {
            if (betaBadge != null)
                betaBadge.Location = new Point(16, ClientSize.Height - betaBadge.Height - 16);
        }

        static string ResolveOculusDashRoot(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
                return @"C:\Program Files\Oculus\Support\oculus-dash";

            string trimmed = Path.GetFullPath(root.Trim().TrimEnd('\\', '/'));
            if (Directory.Exists(Path.Combine(trimmed, @"dash\assets\raw\textures")))
                return trimmed;

            string candidate = Path.Combine(trimmed, "Support", "oculus-dash");
            if (Directory.Exists(candidate))
                return candidate;

            if (string.Equals(Path.GetFileName(trimmed), "the_void", StringComparison.OrdinalIgnoreCase))
            {
                DirectoryInfo d = new DirectoryInfo(trimmed);
                for (int i = 0; i < 6 && d != null; i++)
                {
                    if (string.Equals(d.Name, "oculus-dash", StringComparison.OrdinalIgnoreCase))
                        return d.FullName;
                    d = d.Parent;
                }
            }

            return candidate;
        }

        void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath))
                {
                    onboardingActive = true;
                    return;
                }

                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadAllLines(ConfigPath))
                {
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    map[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
                }

                onboardingActive = !(map.TryGetValue("FirstRunCompleted", out string rawDone) &&
                                     bool.TryParse(rawDone, out bool completed) && completed);

                if (map.TryGetValue("OculusDirectory", out string dir) && !string.IsNullOrWhiteSpace(dir))
                    oculusInstallRoot = dir;

                if (map.TryGetValue("GridPreset", out string grid) && !string.IsNullOrWhiteSpace(grid))
                    selectedGridName = grid;

                if (map.TryGetValue("FogColorHex", out string hex) && !string.IsNullOrWhiteSpace(hex))
                {
                    try { fogColor = ColorTranslator.FromHtml(hex); } catch { }
                }

                if (map.TryGetValue("OculusLogo", out string v1) && bool.TryParse(v1, out bool b1)) optOculusLogo = b1;
                if (map.TryGetValue("ClassicIcons", out string v2) && bool.TryParse(v2, out bool b2)) optClassicIcons = b2;
                if (map.TryGetValue("LegacyGradient", out string v3) && bool.TryParse(v3, out bool b3)) optLegacyGradient = b3;
                if (map.TryGetValue("MuteAmbience", out string v4) && bool.TryParse(v4, out bool b4)) optMuteAmbience = b4;
                if (map.TryGetValue("HomeButton", out string v5) && bool.TryParse(v5, out bool b5)) optHomeButton = b5;
                if (map.TryGetValue("FriendsSearch", out string v6) && bool.TryParse(v6, out bool b6)) optFriendsSearch = b6;

                if (map.TryGetValue("HomeCameraFolder", out string cam)) homeCameraFolder = cam;
                if (map.TryGetValue("HomeWorldsFolder", out string wf)) homeWorldsFolder = wf;
                if (map.TryGetValue("HomeRemittedFolder", out string rf)) homeRemittedFolder = rf;
                if (map.TryGetValue("HomeWorldsManual", out string wm) && bool.TryParse(wm, out bool wmb)) homeWorldsManualOverride = wmb;
                if (map.TryGetValue("HomeRemittedManual", out string rm) && bool.TryParse(rm, out bool rmb)) homeRemittedManualOverride = rmb;
            }
            catch
            {
                onboardingActive = true;
            }
        }

        void SaveConfig()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
                File.WriteAllLines(ConfigPath, new[]
                {
                    "FirstRunCompleted=true",
                    "OculusDirectory=" + oculusInstallRoot,
                    "GridPreset=" + (selectedGridName ?? ""),
                    "FogColorHex=" + ColorTranslator.ToHtml(fogColor),
                    "OculusLogo=" + optOculusLogo,
                    "ClassicIcons=" + optClassicIcons,
                    "LegacyGradient=" + optLegacyGradient,
                    "MuteAmbience=" + optMuteAmbience,
                    "HomeButton=" + optHomeButton,
                    "FriendsSearch=" + optFriendsSearch,
                    "HomeCameraFolder=" + (homeCameraFolder ?? ""),
                    "HomeWorldsFolder=" + (homeWorldsFolder ?? ""),
                    "HomeRemittedFolder=" + (homeRemittedFolder ?? ""),
                    "HomeWorldsManual=" + homeWorldsManualOverride,
                    "HomeRemittedManual=" + homeRemittedManualOverride
                });
            }
            catch { }
        }

        static void EnableDoubleBuffering(params Control[] controls)
        {
            foreach (Control ctrl in controls)
            {
                if (ctrl == null) continue;
                typeof(Control).InvokeMember(
                    "DoubleBuffered",
                    BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.SetProperty,
                    null,
                    ctrl,
                    new object[] { true });
            }
        }

        void LoadEmbeddedAssets()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string[] names = asm.GetManifestResourceNames();

            notifNormalImg = LoadEmbeddedImage(asm, names, "Notification_Icon.png", 36, 36);
            notifIncomingImg = LoadEmbeddedImage(asm, names, "Notification_Icon_Incoming.png", 36, 36);
            settingsImg = LoadEmbeddedImage(asm, names, "Settings_Icon.png", 36, 36);

            foreach (string tileName in TileNames)
            {
                Image img = LoadEmbeddedImage(asm, names, tileName + ".png", 160, 160);
                if (img != null)
                    gridPreviews[tileName] = img;
            }

            oculusRegularFamily = LoadEmbeddedFontFamily(asm, names,
                "OculusSans-Regular.ttf", "OculusSans-Normal.ttf", "OculusSans-Light.ttf");

            oculusBoldFamily = LoadEmbeddedFontFamily(asm, names,
                "OculusSans-Bold.ttf", "OculusSans-SemiBold.ttf", "OculusSans-DemiBold.ttf")
                ?? oculusRegularFamily;

            FontFamily fallback = new FontFamily("Segoe UI");
            FontFamily reg = oculusRegularFamily ?? fallback;
            FontFamily bold = oculusBoldFamily ?? reg;

            fontHero = new Font(reg, 30f, FontStyle.Regular);
            fontSubHero = new Font(reg, 15f, FontStyle.Regular);
            fontNav = new Font(bold, 11f, FontStyle.Regular);
            fontTitle = new Font(bold, 18f, FontStyle.Regular);
            fontSectionTitle = new Font(bold, 12f, FontStyle.Regular);
            fontDrawerTitle = new Font(bold, 13.5f, FontStyle.Regular);
            fontBold = new Font(bold, 10f, FontStyle.Regular);
            fontBody = new Font(reg, 9.5f, FontStyle.Regular);
            fontCaption = new Font(reg, 8.5f, FontStyle.Regular);
        }

        FontFamily LoadEmbeddedFontFamily(Assembly asm, string[] resourceNames, params string[] candidates)
        {
            foreach (string fileName in candidates)
            {
                byte[] data = LoadEmbeddedBytes(asm, resourceNames, fileName);
                if (data == null || data.Length == 0) continue;

                IntPtr ptr = Marshal.AllocCoTaskMem(data.Length);
                var pfc = new PrivateFontCollection();
                try
                {
                    Marshal.Copy(data, 0, ptr, data.Length);
                    pfc.AddMemoryFont(ptr, data.Length);
                    if (pfc.Families.Length > 0)
                    {
                        fontCollections.Add(pfc);
                        fontBuffers.Add(ptr);
                        return pfc.Families[0];
                    }
                }
                catch
                {
                    pfc.Dispose();
                    Marshal.FreeCoTaskMem(ptr);
                }
            }
            return null;
        }

        static byte[] LoadEmbeddedBytes(Assembly asm, string[] resourceNames, string suffix)
        {
            string norm = suffix.Replace("-", "").Replace("_", "").ToLowerInvariant();
            string match = resourceNames.FirstOrDefault(n =>
                n.Replace("-", "").Replace("_", "").ToLowerInvariant().EndsWith("." + norm));

            if (match == null) return null;

            using (Stream s = asm.GetManifestResourceStream(match))
            using (var ms = new MemoryStream())
            {
                if (s == null) return null;
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static Image LoadEmbeddedImage(Assembly asm, string[] resourceNames, string fileName, int width, int height)
        {
            byte[] bytes = LoadEmbeddedBytes(asm, resourceNames, fileName);
            if (bytes == null || bytes.Length == 0) return null;

            using (var ms = new MemoryStream(bytes))
            using (var temp = Image.FromStream(ms))
                return ResizeImage(temp, width, height);
        }

        static Bitmap ResizeImage(Image src, int width, int height)
        {
            var bmp = new Bitmap(width, height);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                g.DrawImage(src, 0, 0, width, height);
            }
            return bmp;
        }

        void BuildTopBar()
        {
            dashTabBtn = MakeNavButton("Dash", 32);
            homeTabBtn = MakeNavButton("Home", 112);
            dashTabBtn.Click += (s, e) => SelectTab(true);
            homeTabBtn.Click += (s, e) => SelectTab(false);

            closeBtn = MakeChromeButton(ChromeGlyph.Close, Color.FromArgb(196, 43, 28));
            closeBtn.Click += (s, e) => Close();

            maxBtn = MakeChromeButton(ChromeGlyph.Maximize, Color.Transparent);
            maxBtn.Click += (s, e) => ToggleMaximize();

            minBtn = MakeChromeButton(ChromeGlyph.Minimize, Color.Transparent);
            minBtn.Click += (s, e) => WindowState = FormWindowState.Minimized;

            settingsBtn = MakeIconButton(settingsImg, "⚙");
            settingsBtn.Click += (s, e) =>
            {
                SelectTab(true);
                SelectDashSection(2);
            };
            boltBtn = MakeIconButton(notifNormalImg, "⚡");
            boltBtn.Click += (s, e) => ToggleDrawer();

            topBar.MouseDown += TopBar_MouseDown;

            topBar.Controls.Add(topBorder);
            topBar.Controls.Add(dashTabBtn);
            topBar.Controls.Add(homeTabBtn);
            topBar.Controls.Add(boltBtn);
            topBar.Controls.Add(settingsBtn);
            topBar.Controls.Add(minBtn);
            topBar.Controls.Add(maxBtn);
            topBar.Controls.Add(closeBtn);
        }

        void InvalidateChromeButtons()
        {
            if (minBtn != null) minBtn.Invalidate();
            if (maxBtn != null) maxBtn.Invalidate();
            if (closeBtn != null) closeBtn.Invalidate();
        }

        void LayoutTopBarRightControls()
        {
            const int chromeWidth = 48;
            const int iconWidth = 48;
            int right = topBar.Width;

            closeBtn.SetBounds(right - chromeWidth, 0, chromeWidth, TopBarHeight);
            maxBtn.SetBounds(right - chromeWidth * 2, 0, chromeWidth, TopBarHeight);
            minBtn.SetBounds(right - chromeWidth * 3, 0, chromeWidth, TopBarHeight);

            settingsBtn.SetBounds(minBtn.Left - iconWidth - 6, 0, iconWidth, TopBarHeight);
            boltBtn.SetBounds(settingsBtn.Left - iconWidth - 2, 0, iconWidth, TopBarHeight);
        }

        void ToggleMaximize()
        {
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
            InvalidateChromeButtons();
        }

        Button MakeChromeButton(ChromeGlyph glyph, Color hoverBg)
        {
            Color restGlyphColor = Color.FromArgb(148, 154, 164);
            Color hoverGlyphColor = Color.White;
            bool hovered = false;
            bool pressed = false;

            var btn = new Button
            {
                Text = string.Empty,
                FlatStyle = FlatStyle.Flat,
                ForeColor = restGlyphColor,
                BackColor = Color.Transparent,
                Cursor = Cursors.Arrow,
                Padding = Padding.Empty,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.Transparent;
            btn.FlatAppearance.MouseDownBackColor = Color.Transparent;

            btn.MouseEnter += (s, e) => { hovered = true; btn.Invalidate(); };
            btn.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { pressed = true; btn.Invalidate(); } };
            btn.MouseUp += (s, e) => { pressed = false; btn.Invalidate(); };
            btn.MouseLeave += (s, e) => { hovered = false; pressed = false; btn.Invalidate(); };

            btn.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                bool showBg = (hovered || pressed) && hoverBg != Color.Transparent;
                if (showBg)
                {
                    Color bg = pressed ? ControlPaint.Dark(hoverBg, 0.12f) : hoverBg;
                    using (var br = new SolidBrush(bg))
                        g.FillRectangle(br, btn.ClientRectangle);
                }

                Color fg = (hovered || pressed) ? hoverGlyphColor : restGlyphColor;
                int cx = btn.Width / 2;
                int cy = btn.Height / 2;

                using (var pen = new Pen(fg, 1.45f)
                {
                    StartCap = LineCap.Flat,
                    EndCap = LineCap.Flat,
                    LineJoin = LineJoin.Miter
                })
                {
                    if (glyph == ChromeGlyph.Minimize)
                    {
                        g.DrawLine(pen, cx - 6, cy + 1, cx + 6, cy + 1);
                    }
                    else if (glyph == ChromeGlyph.Maximize)
                    {
                        g.SmoothingMode = SmoothingMode.None;
                        if (WindowState == FormWindowState.Maximized)
                        {
                            g.DrawRectangle(pen, cx - 3, cy - 6, 8, 8);
                            Color fillBg = showBg ? hoverBg : topBar.BackColor;
                            using (var fillBr = new SolidBrush(fillBg))
                                g.FillRectangle(fillBr, cx - 6, cy - 3, 9, 9);
                            g.DrawRectangle(pen, cx - 6, cy - 3, 8, 8);
                        }
                        else
                        {
                            g.DrawRectangle(pen, cx - 5, cy - 5, 11, 11);
                        }
                    }
                    else if (glyph == ChromeGlyph.Close)
                    {
                        pen.Width = 1.55f;
                        g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                        g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
                    }
                }
            };

            return btn;
        }

        Button MakeIconButton(Image img, string fallback)
        {
            var btn = new Button
            {
                Text = img == null ? fallback : string.Empty,
                Image = img,
                ImageAlign = ContentAlignment.MiddleCenter,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand,
                Padding = Padding.Empty,
                Font = new Font(fontNav.FontFamily, 13.5f, FontStyle.Regular),
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(34, 38, 46);
            btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(46, 51, 61);
            return btn;
        }

        Button MakeNavButton(string text, int x)
        {
            var btn = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(155, 160, 170),
                BackColor = Color.Transparent,
                Location = new Point(x, 0),
                Size = new Size(78, TopBarHeight),
                Cursor = Cursors.Hand,
                Font = fontNav,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.Transparent;
            btn.FlatAppearance.MouseDownBackColor = Color.Transparent;
            return btn;
        }

        Button MakeOculusPillButton(
            string text,
            bool primary = false,
            int width = 136,
            int height = 38,
            Color? backdropColor = null)
        {
            Color surfaceBackdrop = backdropColor ?? Color.White;

            Color restFill = Color.White;
            Color restCasing = Color.FromArgb(20, 22, 26);
            Color restText = Color.FromArgb(20, 22, 26);

            Color activeFill = Color.FromArgb(16, 18, 22);
            Color activeCasing = Color.FromArgb(16, 18, 22);
            Color activeText = Color.White;

            var btn = new Button
            {
                Text = text,
                Font = primary ? fontBold : fontBody,
                ForeColor = restText,
                BackColor = restFill,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(width, height),
                Cursor = Cursors.Hand,
                UseCompatibleTextRendering = false,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = Color.Transparent;
            btn.FlatAppearance.MouseDownBackColor = Color.Transparent;

            float blend = 0f;
            bool hovered = false;
            bool pressed = false;
            var fadeTimer = new Timer { Interval = 16 };
            var sw = new Stopwatch();
            const double fadeDurationMs = 500.0;

            fadeTimer.Tick += (s, e) =>
            {
                if (hovered || pressed || btn.IsDisposed)
                {
                    fadeTimer.Stop();
                    return;
                }

                double progress = sw.Elapsed.TotalMilliseconds / fadeDurationMs;
                if (progress >= 1.0)
                {
                    blend = 0f;
                    fadeTimer.Stop();
                }
                else
                {
                    blend = (float)(1.0 - progress);
                }
                btn.Invalidate();
            };

            Action snapBlack = () =>
            {
                fadeTimer.Stop();
                blend = 1f;
                btn.Invalidate();
            };

            Action startFadeBack = () =>
            {
                if (hovered || pressed) return;
                sw.Restart();
                fadeTimer.Start();
            };

            btn.MouseEnter += (s, e) => { hovered = true; snapBlack(); };
            btn.MouseDown += (s, e) => { if (e.Button != MouseButtons.Left) return; pressed = true; snapBlack(); };
            btn.MouseUp += (s, e) => { pressed = false; startFadeBack(); };
            btn.MouseLeave += (s, e) => { hovered = false; pressed = false; startFadeBack(); };
            btn.Resize += (s, e) => ApplyPillRegion(btn);
            ApplyPillRegion(btn);

            btn.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color parentBg = btn.Parent != null ? btn.Parent.BackColor : surfaceBackdrop;
                g.Clear(parentBg);

                RectangleF rect = new RectangleF(1.25f, 1.25f, btn.Width - 2.5f, btn.Height - 2.5f);
                using (GraphicsPath path = CreateCapsulePath(rect))
                {
                    Color fill = LerpColor(restFill, activeFill, blend);
                    using (var brush = new SolidBrush(fill))
                        g.FillPath(brush, path);

                    Color casing = LerpColor(restCasing, activeCasing, blend);
                    using (var pen = new Pen(casing, primary ? 2.2f : 1.75f))
                        g.DrawPath(pen, path);
                }

                Color textColor = LerpColor(restText, activeText, blend);
                TextRenderer.DrawText(
                    g,
                    btn.Text,
                    btn.Font,
                    btn.ClientRectangle,
                    textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            };

            buttonCleanupActions.Add(() =>
            {
                fadeTimer.Stop();
                fadeTimer.Dispose();
            });

            return btn;
        }

        Control MakeOculusToggle(bool initialState, Action<bool> onChanged)
        {
            bool state = initialState;
            var toggle = new Panel
            {
                Size = new Size(46, 26),
                Cursor = Cursors.Hand,
                BackColor = Color.White
            };
            EnableDoubleBuffering(toggle);

            toggle.Click += (s, e) =>
            {
                state = !state;
                toggle.Invalidate();
                if (onChanged != null) onChanged(state);
            };

            toggle.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(toggle.Parent != null ? toggle.Parent.BackColor : Color.White);

                RectangleF track = new RectangleF(1, 1, toggle.Width - 2, toggle.Height - 2);
                using (GraphicsPath path = CreateCapsulePath(track))
                {
                    Color trackColor = state ? Color.FromArgb(20, 22, 26) : Color.FromArgb(210, 214, 220);
                    using (var br = new SolidBrush(trackColor))
                        g.FillPath(br, path);
                }

                if (state)
                {
                    using (var checkPen = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(checkPen, 10, 13, 13, 16);
                        g.DrawLine(checkPen, 13, 16, 19, 10);
                    }
                    using (var knobBrush = new SolidBrush(Color.White))
                        g.FillEllipse(knobBrush, toggle.Width - 23, 3, 20, 20);
                }
                else
                {
                    using (var knobBrush = new SolidBrush(Color.White))
                        g.FillEllipse(knobBrush, 3, 3, 20, 20);
                }
            };

            return toggle;
        }

        static Color LerpColor(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        static void ApplyPillRegion(Control control)
        {
            if (control.Width <= 2 || control.Height <= 2) return;
            using (GraphicsPath path = CreateCapsulePath(new RectangleF(0, 0, control.Width, control.Height)))
            {
                Region old = control.Region;
                control.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        static GraphicsPath CreateCapsulePath(RectangleF bounds)
        {
            var path = new GraphicsPath();
            float diam = Math.Min(bounds.Width, bounds.Height);

            if (bounds.Width <= diam)
            {
                path.AddEllipse(bounds);
                return path;
            }

            path.AddArc(bounds.X, bounds.Y, diam, diam, 90, 180);
            path.AddArc(bounds.Right - diam, bounds.Y, diam, diam, 270, 180);
            path.CloseFigure();
            return path;
        }

        void TopBar_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks == 2)
            {
                ToggleMaximize();
                return;
            }
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT)
                {
                    Point pt = PointToClient(new Point((int)m.LParam & 0xFFFF, ((int)m.LParam >> 16) & 0xFFFF));
                    if (pt.X <= ResizeBorder && pt.Y <= ResizeBorder) { m.Result = (IntPtr)HTTOPLEFT; return; }
                    if (pt.X >= ClientSize.Width - ResizeBorder && pt.Y <= ResizeBorder) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                    if (pt.X <= ResizeBorder && pt.Y >= ClientSize.Height - ResizeBorder) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                    if (pt.X >= ClientSize.Width - ResizeBorder && pt.Y >= ClientSize.Height - ResizeBorder) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                    if (pt.X <= ResizeBorder) { m.Result = (IntPtr)HTLEFT; return; }
                    if (pt.X >= ClientSize.Width - ResizeBorder) { m.Result = (IntPtr)HTRIGHT; return; }
                    if (pt.Y <= ResizeBorder) { m.Result = (IntPtr)HTTOP; return; }
                    if (pt.Y >= ClientSize.Height - ResizeBorder) { m.Result = (IntPtr)HTBOTTOM; return; }
                }
                return;
            }
            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        void BuildOnboarding()
        {
            onboardingHost.Controls.Add(welcomeStepPanel);
            onboardingHost.Controls.Add(directoryStepPanel);

            welcomeCenterBox = new Panel { Size = new Size(640, 260), BackColor = Color.White };
            var welcomeTitle = new Label
            {
                Text = "Oculus Link Manager",
                Font = fontHero,
                ForeColor = Color.FromArgb(20, 22, 26),
                AutoSize = true,
                UseCompatibleTextRendering = false
            };
            var welcomeBody = new Label
            {
                Text = "Oculus Link Manager is the primary tool behind\nOculus Link Enhancer. Configure your experience now!",
                Font = fontSubHero,
                ForeColor = Color.FromArgb(140, 146, 156),
                TextAlign = ContentAlignment.TopCenter,
                Size = new Size(640, 62),
                Location = new Point(0, 66),
                UseCompatibleTextRendering = false
            };
            var welcomeContinue = MakeOculusPillButton("Continue", primary: true, width: 152, height: 42);
            welcomeContinue.Location = new Point((640 - welcomeContinue.Width) / 2, 156);
            welcomeContinue.Click += (s, e) =>
            {
                welcomeStepPanel.Visible = false;
                directoryStepPanel.Visible = true;
                CenterOnboardingBoxes();
            };

            welcomeCenterBox.Controls.Add(welcomeTitle);
            welcomeCenterBox.Controls.Add(welcomeBody);
            welcomeCenterBox.Controls.Add(welcomeContinue);
            welcomeTitle.Location = new Point((welcomeCenterBox.Width - welcomeTitle.PreferredWidth) / 2, 4);
            welcomeStepPanel.Controls.Add(welcomeCenterBox);

            dirCenterBox = new Panel { Size = new Size(680, 270), BackColor = Color.White };
            var dirTitle = new Label
            {
                Text = "Oculus Link Manager",
                Font = fontHero,
                ForeColor = Color.FromArgb(20, 22, 26),
                AutoSize = true,
                UseCompatibleTextRendering = false
            };
            var dirPrompt = new Label
            {
                Text = "please select your Oculus Directory",
                Font = fontSubHero,
                ForeColor = Color.FromArgb(140, 146, 156),
                AutoSize = true,
                UseCompatibleTextRendering = false
            };
            setupDirValueLabel = new Label
            {
                Text = $"\"{oculusInstallRoot}\"",
                Font = fontSubHero,
                ForeColor = Color.FromArgb(140, 146, 156),
                AutoSize = true,
                UseCompatibleTextRendering = false
            };

            var dirContinue = MakeOculusPillButton("Continue", primary: true, width: 146, height: 42);
            var selectLocationBtn = MakeOculusPillButton("Select Location", primary: false, width: 164, height: 42);

            dirContinue.Location = new Point(182, 166);
            selectLocationBtn.Location = new Point(340, 166);

            selectLocationBtn.Click += (s, e) => PromptSelectOculusDirectory();

            dirContinue.Click += (s, e) =>
            {
                SaveConfig();
                onboardingActive = false;
                onboardingHost.Visible = false;
                SelectTab(isDash: true);
            };

            dirCenterBox.Controls.Add(dirTitle);
            dirCenterBox.Controls.Add(dirPrompt);
            dirCenterBox.Controls.Add(setupDirValueLabel);
            dirCenterBox.Controls.Add(dirContinue);
            dirCenterBox.Controls.Add(selectLocationBtn);

            dirTitle.Location = new Point((dirCenterBox.Width - dirTitle.PreferredWidth) / 2, 4);
            dirPrompt.Location = new Point((dirCenterBox.Width - dirPrompt.PreferredWidth) / 2, 68);
            setupDirValueLabel.Location = new Point((dirCenterBox.Width - setupDirValueLabel.PreferredWidth) / 2, 102);

            directoryStepPanel.Controls.Add(dirCenterBox);
        }

        void PromptSelectOculusDirectory()
        {
            using (var dlg = new FolderBrowserDialog { SelectedPath = oculusInstallRoot })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    oculusInstallRoot = dlg.SelectedPath;
                    SaveConfig();

                    if (setupDirValueLabel != null)
                    {
                        setupDirValueLabel.Text = $"\"{oculusInstallRoot}\"";
                        setupDirValueLabel.Location = new Point((dirCenterBox.Width - setupDirValueLabel.PreferredWidth) / 2, 102);
                    }
                    if (dashTargetCaption != null)
                        dashTargetCaption.Text = "Target: " + ResolveOculusDashRoot(oculusInstallRoot);
                    if (settingsDirValueLabel != null)
                        settingsDirValueLabel.Text = oculusInstallRoot;

                    RedetectHomePaths(clearOverrides: false);
                }
            }
        }

        void CenterOnboardingBoxes()
        {
            if (welcomeCenterBox != null)
                welcomeCenterBox.Location = new Point(
                    Math.Max(16, (onboardingHost.ClientSize.Width - welcomeCenterBox.Width) / 2),
                    Math.Max(24, (onboardingHost.ClientSize.Height - welcomeCenterBox.Height) / 2 - 20));

            if (dirCenterBox != null)
                dirCenterBox.Location = new Point(
                    Math.Max(16, (onboardingHost.ClientSize.Width - dirCenterBox.Width) / 2),
                    Math.Max(24, (onboardingHost.ClientSize.Height - dirCenterBox.Height) / 2 - 20));
        }

        void ShowOnboarding()
        {
            onboardingActive = true;
            welcomeStepPanel.Visible = true;
            directoryStepPanel.Visible = false;
            onboardingHost.Visible = true;
            onboardingHost.BringToFront();
            dashTabBtn.ForeColor = Color.FromArgb(140, 146, 156);
            homeTabBtn.ForeColor = Color.FromArgb(140, 146, 156);
            CenterOnboardingBoxes();
        }

        void SelectTab(bool isDash)
        {
            onboardingHost.Visible = false;
            contentHost.SuspendLayout();
            try
            {
                if (isDash) dashTabView.BringToFront();
                else homeTabView.BringToFront();

                dashTabBtn.ForeColor = isDash ? Color.White : Color.FromArgb(145, 150, 160);
                homeTabBtn.ForeColor = !isDash ? Color.White : Color.FromArgb(145, 150, 160);
            }
            finally
            {
                contentHost.ResumeLayout(false);
            }
        }

        void BuildDashTab()
        {
            dashTabView.Controls.Clear();
            dashTabView.BackColor = Color.White;
            gridTiles.Clear();
            dashNavButtons.Clear();

            dashSidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = SidebarWidth,
                BackColor = Color.White,
                Padding = new Padding(0, 34, 0, 0)
            };
            EnableDoubleBuffering(dashSidebar);

            dashNavIndicator = new Panel
            {
                Size = new Size(3, 24),
                BackColor = Color.FromArgb(20, 22, 26)
            };
            dashSidebar.Controls.Add(dashNavIndicator);

            string[] items = { "Grid Layout", "Options", "General" };
            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                var navBtn = new Button
                {
                    Text = items[i],
                    FlatStyle = FlatStyle.Flat,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Font = fontBold,
                    ForeColor = Color.FromArgb(140, 146, 156),
                    BackColor = Color.White,
                    Location = new Point(44, 34 + i * 44),
                    Size = new Size(140, 32),
                    Cursor = Cursors.Hand,
                    TabStop = false
                };
                navBtn.FlatAppearance.BorderSize = 0;
                navBtn.FlatAppearance.MouseOverBackColor = Color.White;
                navBtn.FlatAppearance.MouseDownBackColor = Color.White;
                navBtn.Click += (s, e) => SelectDashSection(idx);
                dashNavButtons.Add(navBtn);
                dashSidebar.Controls.Add(navBtn);
            }

            dashRightHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                AutoScroll = true
            };
            EnableDoubleBuffering(dashRightHost);

            dashGridSection = BuildDashGridSection();
            dashOptionsSection = BuildDashOptionsSection();
            dashDirSection = BuildDashGeneralSection();

            dashRightHost.Controls.Add(dashDirSection);
            dashRightHost.Controls.Add(dashOptionsSection);
            dashRightHost.Controls.Add(dashGridSection);

            dashTabView.Controls.Add(dashRightHost);
            dashTabView.Controls.Add(dashSidebar);
            dashSidebar.SendToBack();

            SelectDashSection(0);
        }

        void SelectDashSection(int index)
        {
            activeDashSection = index;
            for (int i = 0; i < dashNavButtons.Count; i++)
            {
                dashNavButtons[i].ForeColor = i == index
                    ? Color.FromArgb(20, 22, 26)
                    : Color.FromArgb(145, 150, 158);
            }

            Button activeBtn = dashNavButtons[index];
            dashNavIndicator.Location = new Point(32, activeBtn.Top + 4);
            dashNavIndicator.BringToFront();

            dashGridSection.Visible = index == 0;
            dashOptionsSection.Visible = index == 1;
            dashDirSection.Visible = index == 2;
        }

        Panel BuildDashGridSection()
        {
            var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

            panel.Controls.Add(new Label
            {
                Text = "Grid Layout",
                Font = fontTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(16, 30),
                AutoSize = true
            });

            const int tileSize = 152;
            const int gap = 22;
            const int startX = 16;
            const int startY = 82;

            for (int i = 0; i < TileNames.Length; i++)
            {
                string tileName = TileNames[i];
                var tile = new Panel
                {
                    Size = new Size(tileSize, tileSize),
                    Location = new Point(startX + i * (tileSize + gap), startY),
                    BackColor = Color.FromArgb(242, 244, 247),
                    Cursor = Cursors.Hand,
                    Tag = tileName
                };
                EnableDoubleBuffering(tile);
                tile.Paint += GridTile_Paint;
                tile.Click += GridTile_Click;
                gridTiles.Add(tile);
                panel.Controls.Add(tile);
            }

            panel.Controls.Add(new Panel
            {
                Location = new Point(16, 258),
                Size = new Size(700, 1),
                BackColor = Color.FromArgb(230, 232, 236)
            });

            dashTargetCaption = new Label
            {
                Text = "Target: " + ResolveOculusDashRoot(oculusInstallRoot),
                Font = fontCaption,
                ForeColor = Color.FromArgb(125, 130, 140),
                Location = new Point(16, 274),
                Size = new Size(740, 20)
            };
            panel.Controls.Add(dashTargetCaption);

            var applyBtn = MakeOculusPillButton("Apply", primary: true, width: 132, height: 38);
            applyBtn.Location = new Point(16, 306);
            applyBtn.Click += (s, e) => RunApplyAllPatches(dashStatusLabel);
            panel.Controls.Add(applyBtn);

            var restoreBtn = MakeOculusPillButton("Restore", primary: false, width: 132, height: 38);
            restoreBtn.Location = new Point(160, 306);
            restoreBtn.Click += (s, e) => RunRestoreAllPatches(dashStatusLabel);
            panel.Controls.Add(restoreBtn);

            var fogBtn = MakeOculusPillButton("Pick Fog Color", primary: false, width: 156, height: 38);
            fogBtn.Location = new Point(316, 306);
            fogBtn.Click += (s, e) =>
            {
                using (var dlg = new ColorDialog { Color = fogColor, FullOpen = true })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        fogColor = dlg.Color;
                        if (fogColorDot != null) fogColorDot.Invalidate();
                        SaveConfig();
                    }
                }
            };
            panel.Controls.Add(fogBtn);

            fogColorDot = new Panel
            {
                Size = new Size(34, 34),
                Location = new Point(fogBtn.Right + 14, 308),
                BackColor = Color.White,
                Cursor = Cursors.Hand
            };
            EnableDoubleBuffering(fogColorDot);
            fogColorDot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(Color.White);
                using (var br = new SolidBrush(fogColor))
                    e.Graphics.FillEllipse(br, 2, 2, fogColorDot.Width - 5, fogColorDot.Height - 5);
                using (var pen = new Pen(Color.FromArgb(190, 195, 204), 1.2f))
                    e.Graphics.DrawEllipse(pen, 2, 2, fogColorDot.Width - 5, fogColorDot.Height - 5);
            };
            fogColorDot.Click += (s, e) => fogBtn.PerformClick();
            panel.Controls.Add(fogColorDot);

            dashStatusLabel = new Label
            {
                Text = "Select a grid tile and fog color, then click Apply to patch Oculus Dash.",
                Font = fontCaption,
                ForeColor = Color.FromArgb(125, 130, 140),
                Location = new Point(16, 360),
                Size = new Size(740, 48)
            };
            panel.Controls.Add(dashStatusLabel);

            return panel;
        }

        void AddToggleRow(Panel panel, int y, string title, string subtitle, bool initial, Action<bool> onChanged)
        {
            panel.Controls.Add(new Label
            {
                Text = title,
                Font = fontSectionTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(16, y),
                AutoSize = true
            });
            panel.Controls.Add(new Label
            {
                Text = subtitle,
                Font = fontBody,
                ForeColor = Color.FromArgb(135, 140, 150),
                Location = new Point(16, y + 23),
                AutoSize = true
            });
            var toggle = MakeOculusToggle(initial, v =>
            {
                onChanged(v);
                SaveConfig();
            });
            toggle.Location = new Point(560, y + 8);
            panel.Controls.Add(toggle);

            panel.Controls.Add(new Panel
            {
                Location = new Point(16, y + 54),
                Size = new Size(600, 1),
                BackColor = Color.FromArgb(230, 232, 236)
            });
        }

        Panel BuildDashOptionsSection()
        {
            var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };

            panel.Controls.Add(new Label
            {
                Text = "Options",
                Font = fontTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(16, 30),
                AutoSize = true
            });

            int y = 78;
            AddToggleRow(panel, y,
                "Restore Oculus Logo on the Dash's Bar",
                "Replaces vrBelt_dash_infinity_color.png with the classic Oculus logo.",
                optOculusLogo, v => optOculusLogo = v);
            y += 68;

            AddToggleRow(panel, y,
                "Restore Legacy Dash Icons",
                "Replaces oc_icon*.png assets in the Dash JS folder.",
                optClassicIcons, v => optClassicIcons = v);
            y += 68;

            AddToggleRow(panel, y,
                "Restore Legacy Gradient",
                "Patches reactnative.bundle with the classic 2016 panel gradient.",
                optLegacyGradient, v => optLegacyGradient = v);
            y += 68;

            AddToggleRow(panel, y,
                "Mute Dash Ambience",
                "Flips enableVoidSound to disabled inside reactnative.bundle.",
                optMuteAmbience, v => optMuteAmbience = v);
            y += 82;

            panel.Controls.Add(new Label
            {
                Text = "Experimental",
                Font = fontSectionTitle,
                ForeColor = Color.FromArgb(215, 58, 58),
                Location = new Point(16, y),
                AutoSize = true
            });
            y += 30;

            AddToggleRow(panel, y,
                "Restore Oculus Home Button",
                "Re-enables the Worlds / Home button on the Oculus Dash bar.",
                optHomeButton, v => optHomeButton = v);
            y += 68;

            AddToggleRow(panel, y,
                "Restore Friends List & Search",
                "Patches the People section and menu height in reactnative.bundle.",
                optFriendsSearch, v => optFriendsSearch = v);
            y += 74;

            var applyBtn = MakeOculusPillButton("Apply Changes", primary: true, width: 156, height: 38);
            applyBtn.Location = new Point(16, y);
            applyBtn.Click += (s, e) => RunApplyAllPatches(optionsStatusLabel);
            panel.Controls.Add(applyBtn);

            optionsStatusLabel = new Label
            {
                Text = "Changes apply to oculus-dash when you click Apply Changes.",
                Font = fontCaption,
                ForeColor = Color.FromArgb(125, 130, 140),
                Location = new Point(186, y + 11),
                Size = new Size(440, 28)
            };
            panel.Controls.Add(optionsStatusLabel);

            return panel;
        }

        Panel BuildDashGeneralSection()
        {
            var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

            panel.Controls.Add(new Label
            {
                Text = "General",
                Font = fontTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(16, 30),
                AutoSize = true
            });

            panel.Controls.Add(new Label
            {
                Text = "Oculus Directory",
                Font = fontSectionTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(16, 86),
                AutoSize = true
            });

            settingsDirValueLabel = new Label
            {
                Text = oculusInstallRoot,
                Font = fontBody,
                ForeColor = Color.FromArgb(135, 140, 150),
                Location = new Point(16, 110),
                Size = new Size(440, 22)
            };
            panel.Controls.Add(settingsDirValueLabel);

            var changeDirBtn = MakeOculusPillButton("Change Directory", primary: false, width: 158, height: 36);
            changeDirBtn.Location = new Point(458, 90);
            changeDirBtn.Click += (s, e) => PromptSelectOculusDirectory();
            panel.Controls.Add(changeDirBtn);

            panel.Controls.Add(new Panel { Location = new Point(16, 150), Size = new Size(600, 1), BackColor = Color.FromArgb(230, 232, 236) });

            var versionLabel = new Label
            {
                Text = $"Oculus Link Manager {CurrentVersion} (Setup {SetupVersion})",
                Font = fontBody,
                ForeColor = Color.FromArgb(140, 145, 155),
                Location = new Point(16, 180),
                Size = new Size(600, 24),
                TextAlign = ContentAlignment.MiddleCenter
            };
            panel.Controls.Add(versionLabel);

            return panel;
        }

        void GridTile_Click(object sender, EventArgs e)
        {
            var panel = sender as Panel;
            string name = panel != null ? panel.Tag as string : null;
            if (name != null)
            {
                selectedGridName = string.Equals(selectedGridName, name, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : name;
                SaveConfig();
                foreach (var t in gridTiles) t.Invalidate();
            }
        }

        void GridTile_Paint(object sender, PaintEventArgs e)
        {
            var tile = sender as Panel;
            if (tile == null) return;
            string key = tile.Tag as string ?? string.Empty;
            bool selected = string.Equals(key, selectedGridName, StringComparison.OrdinalIgnoreCase);
            bool isLightGrid = key.IndexOf("white", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               key.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (gridPreviews.TryGetValue(key, out Image preview) && preview != null)
            {
                g.DrawImage(preview, new Rectangle(0, 0, tile.Width, tile.Height));
            }
            else
            {
                using (var br = new SolidBrush(isLightGrid ? Color.White : Color.FromArgb(30, 32, 38)))
                    g.FillRectangle(br, tile.ClientRectangle);
            }

            if (isLightGrid)
            {
                using (var gridPen = new Pen(Color.FromArgb(55, 0, 0, 0), 1f))
                {
                    const int step = 19;
                    for (int x = step; x < tile.Width; x += step)
                        g.DrawLine(gridPen, x, 0, x, tile.Height);
                    for (int y = step; y < tile.Height; y += step)
                        g.DrawLine(gridPen, 0, y, tile.Width, y);
                }

                using (var outerPen = new Pen(Color.FromArgb(145, 0, 0, 0), 1.25f))
                    g.DrawRectangle(outerPen, 0.6f, 0.6f, tile.Width - 1.2f, tile.Height - 1.2f);
            }

            if (selected)
            {
                using (var borderPen = new Pen(Color.FromArgb(0, 120, 255), 5f))
                    g.DrawRectangle(borderPen, 2.5f, 2.5f, tile.Width - 5f, tile.Height - 5f);

                Point[] badge =
                {
                    new Point(0, 0),
                    new Point(58, 0),
                    new Point(0, 58)
                };
                using (var badgeBrush = new SolidBrush(Color.FromArgb(0, 120, 255)))
                    g.FillPolygon(badgeBrush, badge);

                using (var checkPen = new Pen(Color.White, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(checkPen, 11, 22, 18, 29);
                    g.DrawLine(checkPen, 18, 29, 31, 14);
                }
            }
        }

        void BuildHomeTab()
        {
            homeTabView.Controls.Clear();
            homeTabView.BackColor = Color.White;

            if (string.IsNullOrWhiteSpace(homeCameraFolder))
                homeCameraFolder = ResolveHomeCameraFolder();

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 296,
                BackColor = Color.White
            };

            header.Controls.Add(new Label
            {
                Text = "Virtual Home",
                Font = fontTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(24, 18),
                AutoSize = true
            });

            AddHomePathsSection(header, 56);

            homeAlbumPathLabel = new Label
            {
                Text = "Camera Album: " + (string.IsNullOrWhiteSpace(homeCameraFolder) ? "Not detected" : homeCameraFolder),
                Font = fontCaption,
                ForeColor = Color.FromArgb(125, 130, 140),
                Location = new Point(24, 244),
                Size = new Size(740, 18)
            };
            header.Controls.Add(homeAlbumPathLabel);

            var browseBtn = MakeOculusPillButton("Browse Folder", primary: false, width: 136, height: 30);
            browseBtn.Location = new Point(24, 264);
            browseBtn.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { SelectedPath = homeCameraFolder ?? "" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        homeCameraFolder = dlg.SelectedPath;
                        homeAlbumPathLabel.Text = "Camera Album: " + homeCameraFolder;
                        homeAlbumPanel.LoadFolder(homeCameraFolder, includeSubfolders: true);
                        SaveConfig();
                    }
                }
            };
            header.Controls.Add(browseBtn);

            var refreshBtn = MakeOculusPillButton("Refresh", primary: false, width: 104, height: 30);
            refreshBtn.Location = new Point(168, 264);
            refreshBtn.Click += (s, e) => homeAlbumPanel.LoadFolder(homeCameraFolder, includeSubfolders: true);
            header.Controls.Add(refreshBtn);

            homeShapeCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = fontBody,
                Location = new Point(282, 266),
                Size = new Size(140, 28)
            };
            homeShapeCombo.Items.AddRange(new object[] { "Chamfered", "Rectangle", "DiagonalCut" });
            homeShapeCombo.SelectedIndex = 0;
            homeShapeCombo.SelectedIndexChanged += (s, e) =>
            {
                SharpTileShape shape;
                if (homeShapeCombo.SelectedItem != null &&
                    Enum.TryParse(homeShapeCombo.SelectedItem.ToString(), out shape))
                {
                    homeAlbumPanel.TileShape = shape;
                    homeAlbumPanel.LoadFolder(homeCameraFolder, includeSubfolders: true);
                }
            };
            header.Controls.Add(homeShapeCombo);

            homeAlbumPanel = new HomePhotoAlbumPanel
            {
                Dock = DockStyle.Fill,
                TileShape = SharpTileShape.Chamfered
            };
            homeAlbumPanel.PhotoActivated += path =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch { }
            };
            homeAlbumPanel.LoadFolder(homeCameraFolder, includeSubfolders: true);

            homeTabView.Controls.Add(homeAlbumPanel);
            homeTabView.Controls.Add(header);
        }

        void AddHomePathsSection(Control parent, int topY)
        {
            var section = new Panel
            {
                Location = new Point(24, topY),
                Size = new Size(740, 178),
                BackColor = Color.FromArgb(248, 249, 251),
                BorderStyle = BorderStyle.FixedSingle
            };

            section.Controls.Add(new Label
            {
                Text = "Detected Home Paths",
                Font = fontSectionTitle,
                ForeColor = Color.FromArgb(20, 22, 26),
                Location = new Point(16, 12),
                AutoSize = true
            });

            var redetectBtn = MakeOculusPillButton("Re-detect", primary: false, width: 112, height: 28);
            redetectBtn.Location = new Point(612, 10);
            redetectBtn.Click += (s, e) => RedetectHomePaths(clearOverrides: true);
            section.Controls.Add(redetectBtn);

            section.Controls.Add(new Label { Text = "oculus-worlds", Font = fontBold, Location = new Point(16, 52), Size = new Size(125, 22) });
            homeWorldsPathBox = new TextBox { Font = fontBody, Location = new Point(144, 49), Size = new Size(340, 26), ReadOnly = true, BackColor = Color.White };
            homeWorldsStatusLabel = new Label { Font = fontCaption, Location = new Point(492, 54), Size = new Size(112, 20) };
            var browseWorldsBtn = MakeOculusPillButton("Set...", primary: false, width: 108, height: 28);
            browseWorldsBtn.Location = new Point(616, 48);
            browseWorldsBtn.Click += (s, e) => SetHomePathManually(isWorlds: true);

            section.Controls.Add(homeWorldsPathBox);
            section.Controls.Add(homeWorldsStatusLabel);
            section.Controls.Add(browseWorldsBtn);

            section.Controls.Add(new Label { Text = "Home Remitted", Font = fontBold, Location = new Point(16, 102), Size = new Size(125, 22) });
            homeRemittedPathBox = new TextBox { Font = fontBody, Location = new Point(144, 99), Size = new Size(340, 26), ReadOnly = true, BackColor = Color.White };
            homeRemittedStatusLabel = new Label { Font = fontCaption, Location = new Point(492, 104), Size = new Size(112, 20) };
            var browseRemittedBtn = MakeOculusPillButton("Set...", primary: false, width: 108, height: 28);
            browseRemittedBtn.Location = new Point(616, 98);
            browseRemittedBtn.Click += (s, e) => SetHomePathManually(isWorlds: false);

            section.Controls.Add(homeRemittedPathBox);
            section.Controls.Add(homeRemittedStatusLabel);
            section.Controls.Add(browseRemittedBtn);

            var launchRemittedBtn = MakeOculusPillButton("Launch Home Remitted", primary: true, width: 192, height: 30);
            launchRemittedBtn.Location = new Point(16, 138);
            launchRemittedBtn.Click += (s, e) => LaunchHomeRemitted();
            section.Controls.Add(launchRemittedBtn);

            homeLaunchStatusLabel = new Label
            {
                Text = "Auto-detects Home2-Win64-Shipping.exe, Home2Remitted.exe, and Documents\\Oculus Home\\Camera.",
                Font = fontCaption,
                ForeColor = Color.FromArgb(125, 130, 140),
                Location = new Point(218, 144),
                Size = new Size(506, 24)
            };
            section.Controls.Add(homeLaunchStatusLabel);

            parent.Controls.Add(section);
            RedetectHomePaths(clearOverrides: false);
        }

        void LaunchHomeRemitted()
        {
            string exePath = FindHomeRemittedExe(homeRemittedFolder);
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                if (homeLaunchStatusLabel != null)
                {
                    homeLaunchStatusLabel.ForeColor = Color.FromArgb(180, 95, 20);
                    homeLaunchStatusLabel.Text = "Home2Remitted.exe not found in the selected folder.";
                }
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = true
                });

                if (homeLaunchStatusLabel != null)
                {
                    homeLaunchStatusLabel.ForeColor = Color.FromArgb(30, 120, 60);
                    homeLaunchStatusLabel.Text = "Launched: " + exePath;
                }
            }
            catch (Exception ex)
            {
                if (homeLaunchStatusLabel != null)
                {
                    homeLaunchStatusLabel.ForeColor = Color.FromArgb(196, 43, 28);
                    homeLaunchStatusLabel.Text = "Launch failed: " + ex.Message;
                }
            }
        }

        void RedetectHomePaths(bool clearOverrides)
        {
            if (clearOverrides)
            {
                homeWorldsManualOverride = false;
                homeRemittedManualOverride = false;
                homeWorldsFolder = null;
                homeRemittedFolder = null;
                homeCameraFolder = null;
            }

            if (!homeWorldsManualOverride || string.IsNullOrWhiteSpace(homeWorldsFolder))
                homeWorldsFolder = AutoDetectWorldsFolder();

            if (!homeRemittedManualOverride || string.IsNullOrWhiteSpace(homeRemittedFolder))
                homeRemittedFolder = AutoDetectHomeRemittedFolder();

            if (string.IsNullOrWhiteSpace(homeCameraFolder))
                homeCameraFolder = ResolveHomeCameraFolder();

            RefreshHomePathLabels();
            if (homeAlbumPathLabel != null)
                homeAlbumPathLabel.Text = "Camera Album: " + homeCameraFolder;
            if (homeAlbumPanel != null)
                homeAlbumPanel.LoadFolder(homeCameraFolder, includeSubfolders: true);

            SaveConfig();
        }

        void SetHomePathManually(bool isWorlds)
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = isWorlds ? "Select your oculus-worlds folder" : "Select your Home2Remitted folder",
                SelectedPath = isWorlds ? (homeWorldsFolder ?? "") : (homeRemittedFolder ?? "")
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string chosen = dlg.SelectedPath.TrimEnd('\\', '/');
                if (isWorlds)
                {
                    if (string.Equals(Path.GetFileName(chosen), "Home2", StringComparison.OrdinalIgnoreCase) &&
                        Directory.Exists(chosen))
                    {
                        var parentInfo = Directory.GetParent(chosen);
                        string parent = parentInfo != null ? parentInfo.FullName : null;
                        if (!string.IsNullOrEmpty(parent) &&
                            IsValidWorldsFolder(Path.Combine(parent, "oculus-worlds")))
                            chosen = Path.Combine(parent, "oculus-worlds");
                    }
                    homeWorldsFolder = chosen;
                    homeWorldsManualOverride = true;
                }
                else
                {
                    if (File.Exists(chosen) && string.Equals(Path.GetFileName(chosen), "Home2Remitted.exe", StringComparison.OrdinalIgnoreCase))
                        chosen = Path.GetDirectoryName(chosen);

                    homeRemittedFolder = chosen;
                    homeRemittedManualOverride = true;
                }

                RefreshHomePathLabels();
                SaveConfig();
            }
        }

        void RefreshHomePathLabels()
        {
            if (homeWorldsPathBox != null) homeWorldsPathBox.Text = homeWorldsFolder ?? "";
            if (homeWorldsStatusLabel != null)
            {
                bool ok = IsValidWorldsFolder(homeWorldsFolder);
                homeWorldsStatusLabel.ForeColor = ok ? Color.FromArgb(30, 120, 60) : Color.FromArgb(180, 95, 20);
                homeWorldsStatusLabel.Text = ok ? (homeWorldsManualOverride ? "Manual (OK)" : "Detected") : "Not found";
            }

            if (homeRemittedPathBox != null) homeRemittedPathBox.Text = homeRemittedFolder ?? "";
            if (homeRemittedStatusLabel != null)
            {
                bool ok = !string.IsNullOrEmpty(FindHomeRemittedExe(homeRemittedFolder));
                homeRemittedStatusLabel.ForeColor = ok ? Color.FromArgb(30, 120, 60) : Color.FromArgb(180, 95, 20);
                homeRemittedStatusLabel.Text = ok ? (homeRemittedManualOverride ? "Manual (OK)" : "Detected") : "Not found";
            }
        }

        string AutoDetectWorldsFolder()
        {
            string dashRoot = ResolveOculusDashRoot(oculusInstallRoot);
            DirectoryInfo dashDir = new DirectoryInfo(dashRoot);
            string supportDir = dashDir.Parent != null ? dashDir.Parent.FullName : dashRoot;

            var candidates = new List<string>
            {
                Path.Combine(supportDir, "oculus-worlds"),
                Path.Combine(dashRoot, "oculus-worlds")
            };

            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    string root = drive.Name.TrimEnd('\\');
                    candidates.Add(root + @"\Program Files\Oculus\Support\oculus-worlds");
                    candidates.Add(root + @"\Oculus\Support\oculus-worlds");
                }
                catch { }
            }

            return candidates.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(IsValidWorldsFolder) ?? candidates[0];
        }

        static bool IsValidWorldsFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;
            return File.Exists(Path.Combine(folder, "Home2", "Binaries", "Win64", "Home2-Win64-Shipping.exe"));
        }

        static string AutoDetectHomeRemittedFolder()
        {
            var candidates = new List<string>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    string root = drive.Name.TrimEnd('\\');
                    candidates.Add(root + @"\Program Files\Home2Remitted");
                    candidates.Add(root + @"\Program Files (x86)\Home2Remitted");
                }
                catch { }
            }

            return candidates.Distinct(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(c => !string.IsNullOrEmpty(FindHomeRemittedExe(c)))
                ?? candidates.FirstOrDefault()
                ?? @"C:\Program Files\Home2Remitted";
        }

        static string FindHomeRemittedExe(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
            string direct = Path.Combine(folder, "Home2Remitted.exe");
            if (File.Exists(direct)) return direct;
            try { return Directory.GetFiles(folder, "Home2Remitted.exe", SearchOption.AllDirectories).FirstOrDefault(); }
            catch { return null; }
        }

        string ResolveHomeCameraFolder()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dashRoot = ResolveOculusDashRoot(oculusInstallRoot);

            string[] candidates =
            {
                Path.Combine(docs, "Oculus Home", "Camera"),
                Path.Combine(docs, "Oculus Home"),
                Path.Combine(pics, "Oculus"),
                Path.Combine(pics, "Oculus Home"),
                Path.Combine(docs, "Oculus", "Screenshots"),
                Path.Combine(localApp, "Oculus", "Screenshots"),
                Path.Combine(dashRoot, "Screenshots")
            };

            return candidates.FirstOrDefault(Directory.Exists) ?? Path.Combine(docs, "Oculus Home");
        }

        void BuildNotificationDrawer()
        {
            scrim.Click += (s, e) => CloseDrawer();

            drawer.Controls.Add(new Label
            {
                Text = "Notifications",
                ForeColor = Color.White,
                Font = fontDrawerTitle,
                Location = new Point(20, 18),
                AutoSize = true
            });

            drawerStatusLabel = new Label
            {
                Text = "Checking GitHub builds...",
                ForeColor = Color.FromArgb(200, 205, 214),
                Font = fontBold,
                Location = new Point(20, 64),
                Size = new Size(DrawerWidth - 40, 24)
            };

            drawerDetailLabel = new Label
            {
                Text = "Manager: " + CurrentVersion + "\nSetup: " + SetupVersion,
                ForeColor = Color.FromArgb(155, 162, 175),
                Font = fontBody,
                Location = new Point(20, 92),
                Size = new Size(DrawerWidth - 40, 72)
            };

            openReleaseBtn = MakeOculusPillButton(
                "View Release",
                primary: true,
                width: 138,
                height: 36,
                backdropColor: Color.FromArgb(24, 26, 31));
            openReleaseBtn.Enabled = false;
            openReleaseBtn.Location = new Point(20, 180);
            openReleaseBtn.Click += (s, e) =>
            {
                try { Process.Start(releasesUrl); } catch { }
            };

            drawer.Controls.Add(drawerStatusLabel);
            drawer.Controls.Add(drawerDetailLabel);
            drawer.Controls.Add(openReleaseBtn);
        }

        void ToggleDrawer()
        {
            if (drawerOpen) CloseDrawer();
            else OpenDrawer();
        }

        void OpenDrawer()
        {
            drawerOpen = true;
            scrim.Visible = true;
            drawer.Visible = true;
            scrim.BringToFront();
            drawer.BringToFront();
            slideTimer.Start();
        }

        void CloseDrawer()
        {
            drawerOpen = false;
            slideTimer.Start();
        }

        void OnSlideTick(object sender, EventArgs e)
        {
            int targetX = drawerOpen ? ClientSize.Width - DrawerWidth : ClientSize.Width;
            int delta = targetX - drawer.Left;
            int step = Math.Sign(delta) * Math.Max(12, Math.Abs(delta) / 4);

            if (Math.Abs(delta) <= Math.Abs(step))
            {
                drawer.Left = targetX;
                slideTimer.Stop();
                if (!drawerOpen)
                {
                    drawer.Visible = false;
                    scrim.Visible = false;
                }
            }
            else
            {
                drawer.Left += step;
            }
        }

        void LayoutOverlay()
        {
            scrim.Bounds = new Rectangle(0, TopBarHeight, ClientSize.Width, ClientSize.Height - TopBarHeight);
            int targetLeft = drawerOpen ? ClientSize.Width - DrawerWidth : ClientSize.Width;
            drawer.Bounds = new Rectangle(targetLeft, TopBarHeight, DrawerWidth, ClientSize.Height - TopBarHeight);
        }

        async Task RefreshUpdatesAsync()
        {
            ReleaseCheckResult info = await updateService.CheckLatestAsync(CurrentVersion);
            if (IsDisposed) return;

            releasesUrl = info.ReleasesUrl;

            if (!info.CheckedOk)
            {
                if (notifNormalImg != null) boltBtn.Image = notifNormalImg;
                boltBtn.ForeColor = Color.FromArgb(180, 184, 192);
                drawerStatusLabel.Text = "Couldn't reach GitHub";
                drawerDetailLabel.Text = $"Manager: {CurrentVersion}\nSetup: {SetupVersion}\nOffline or rate-limited.";
                openReleaseBtn.Enabled = true;
                return;
            }

            if (info.UpdateAvailable && notifIncomingImg != null)
                boltBtn.Image = notifIncomingImg;
            else if (notifNormalImg != null)
                boltBtn.Image = notifNormalImg;

            boltBtn.ForeColor = info.UpdateAvailable ? Color.FromArgb(80, 180, 255) : Color.White;
            string preTag = info.IsPrerelease ? " (pre-release)" : "";
            drawerStatusLabel.Text = info.UpdateAvailable
                ? $"New build: {info.LatestTag}{preTag}"
                : $"Up to date ({CurrentVersion})";
            drawerDetailLabel.Text = info.UpdateAvailable
                ? $"Manager: {CurrentVersion}\nSetup: {SetupVersion}\nLatest tag: {info.LatestTag}"
                : $"Manager: {CurrentVersion}\nSetup: {SetupVersion}";
            openReleaseBtn.Enabled = info.UpdateAvailable;
        }

        void CleanupResources()
        {
            foreach (var cleanup in buttonCleanupActions)
            {
                try { cleanup(); } catch { }
            }
            buttonCleanupActions.Clear();

            if (slideTimer != null) slideTimer.Dispose();
            if (fontHero != null) fontHero.Dispose();
            if (fontSubHero != null) fontSubHero.Dispose();
            if (fontNav != null) fontNav.Dispose();
            if (fontTitle != null) fontTitle.Dispose();
            if (fontSectionTitle != null) fontSectionTitle.Dispose();
            if (fontDrawerTitle != null) fontDrawerTitle.Dispose();
            if (fontBold != null) fontBold.Dispose();
            if (fontBody != null) fontBody.Dispose();
            if (fontCaption != null) fontCaption.Dispose();

            foreach (var pfc in fontCollections) pfc.Dispose();
            fontCollections.Clear();

            foreach (var ptr in fontBuffers) Marshal.FreeCoTaskMem(ptr);
            fontBuffers.Clear();

            foreach (var img in gridPreviews.Values)
                if (img != null) img.Dispose();
            gridPreviews.Clear();

            if (notifNormalImg != null) notifNormalImg.Dispose();
            if (notifIncomingImg != null) notifIncomingImg.Dispose();
            if (settingsImg != null) settingsImg.Dispose();
        }
    }
}
