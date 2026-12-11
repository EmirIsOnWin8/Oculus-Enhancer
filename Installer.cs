using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace OculusDashEnhancer
{
    public static class Res
    {
        static string Norm(string s) { return s.Replace("-", "").Replace("_", "").ToLowerInvariant(); }

        static string FindManifestName(string fileName)
        {
            var asm = Assembly.GetExecutingAssembly();
            string suffix = "." + Norm(fileName);
            return asm.GetManifestResourceNames().FirstOrDefault(n => Norm(n).EndsWith(suffix));
        }

        static string DiskPath(string fileName)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", fileName);
        }

        public static bool Exists(string fileName)
        {
            return FindManifestName(fileName) != null || File.Exists(DiskPath(fileName));
        }

        public static Stream Open(string fileName)
        {
            string name = FindManifestName(fileName);
            if (name != null) return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (File.Exists(DiskPath(fileName))) return File.OpenRead(DiskPath(fileName));
            throw new FileNotFoundException("Missing embedded asset: " + fileName);
        }

        public static System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, Func<Stream>>> ListByPrefix(string prefix)
        {
            var asm = Assembly.GetExecutingAssembly();
            var found = new System.Collections.Generic.Dictionary<string, Func<Stream>>(StringComparer.OrdinalIgnoreCase);

            foreach (string n in asm.GetManifestResourceNames())
            {
                int i = n.IndexOf(".Assets.", StringComparison.OrdinalIgnoreCase);
                if (i < 0) continue;
                string file = n.Substring(i + ".Assets.".Length);
                if (!file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string resName = n;
                found[file] = () => asm.GetManifestResourceStream(resName);
            }

            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
            if (Directory.Exists(dir))
                foreach (string f in Directory.GetFiles(dir, prefix + "*"))
                {
                    string path = f;
                    string file = Path.GetFileName(f);
                    if (!found.ContainsKey(file)) found[file] = () => File.OpenRead(path);
                }

            return found.ToList();
        }

        public static Image LoadImage(string fileName)
        {
            using (var s = Open(fileName))
            using (var img = Image.FromStream(s))
                return new Bitmap(img);
        }
    }

    public static class DashPatcher
    {
        public const string GridTarget = @"dash\assets\raw\textures\environment\the_void\grid_plane_006.dds";
        public const string FogTarget = @"dash\data\shaders\theVoid\theVoidUniforms.glsl";
        public const string LogoTarget = @"dash\assets\raw\textures\belt\vrBelt_dash_infinity_color.png";
        public const string IconsDir = @"dash\data\js\assets\src\ocicon\assets";
        public const string BundleRel = @"dash\data\js\assets\reactnative.bundle";
        const string IconPrefix = "oc_icon";
        const string IconAddedManifest = ".dash-enhancer-added.txt";
        const string LogoAsset = "vrBelt_dash_infinity_color.png";

        public static bool IsValidRoot(string root)
        {
            return !string.IsNullOrEmpty(root) &&
                   Directory.Exists(Path.Combine(root, @"dash\assets\raw\textures"));
        }

        public static string Apply(string root, string gridName, bool oculusLogo, bool classicIcons,
                                   bool legacyGradient, bool homeButton, bool friendsTabs, Color fog)
        {
            string grid = Path.Combine(root, GridTarget);
            if (gridName != null) Replace(grid, gridName + ".dds");
            else Restore(grid);

            string logo = Path.Combine(root, LogoTarget);
            if (oculusLogo) Replace(logo, LogoAsset);
            else Restore(logo);

            ApplyIcons(root, classicIcons, homeButton);

            ApplyFog(root, fog);

            try
            {
                string w = ApplyBundle(root, legacyGradient, homeButton, friendsTabs);
                return w == null ? null : "Some dash UI patches (gradient / Home button / Friends tabs) were skipped:\n\n" + w;
            }
            catch (Exception ex)
            {
                return "The dash UI patch (gradient / Home button / Friends tabs) was not applied:\n" + ex.Message +
                       "\n\nEverything else was applied, and reactnative.bundle was left unchanged.";
            }
        }

        static void ApplyIcons(string root, bool classic, bool homeOnly)
        {
            string dir = Path.Combine(root, IconsDir);
            bool want = classic || homeOnly;

            if (!Directory.Exists(dir))
            {
                if (want) throw new DirectoryNotFoundException("Dash icon folder not found:\n" + dir);
                return;
            }

            string manifest = Path.Combine(dir, IconAddedManifest);
            if (File.Exists(manifest))
            {
                foreach (string line in File.ReadAllLines(manifest))
                {
                    string f = line.Trim();
                    if (f.Length == 0) continue;
                    string p = Path.Combine(dir, Path.GetFileName(f));
                    if (File.Exists(p)) File.Delete(p);
                }
                File.Delete(manifest);
            }
            foreach (string bak in Directory.GetFiles(dir, "*.png.orig"))
                File.Copy(bak, bak.Substring(0, bak.Length - ".orig".Length), true);
            if (!want) return;

            var icons = Res.ListByPrefix(IconPrefix)
                .Where(k => k.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                            (classic || k.Key.StartsWith("oc_icon_home", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (icons.Count == 0)
                throw new FileNotFoundException("No matching oc_icon*.png files are built into the app (Assets folder, Build Action = Embedded Resource).");

            var added = new System.Collections.Generic.List<string>();
            foreach (var icon in icons)
            {
                string target = Path.Combine(dir, icon.Key);
                if (File.Exists(target)) Backup(target); else added.Add(icon.Key);
                using (var src = icon.Value())
                using (var dst = File.Create(target))
                    src.CopyTo(dst);
            }
            if (added.Count > 0) File.WriteAllLines(manifest, added);
        }

        class BundleRule
        {
            public string Name, OldFile, NewFile;
            public string Old, New;
            public Regex Existing;
        }

        static string ReadRule(string assetName)
        {
            if (!Res.Exists(assetName)) return null;
            using (var s = Res.Open(assetName))
            using (var r = new StreamReader(s, new UTF8Encoding(false)))
                return r.ReadToEnd().TrimEnd('\r', '\n');
        }

        static string Sha1Hex(string path)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        static int CountOf(string text, string needle)
        {
            int count = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { count++; i += needle.Length; }
            return count;
        }

        static string ApplyBundle(string root, bool gradient, bool home, bool friends)
        {
            string bundle = Path.Combine(root, BundleRel);
            string sha = bundle + ".sha1", orig = bundle + ".orig", shaOrig = sha + ".orig", marker = bundle + ".enhancer";

            if (!File.Exists(bundle))
            {
                if (gradient || home || friends) throw new FileNotFoundException("reactnative.bundle not found:\n" + bundle);
                return null;
            }

            bool ours = File.Exists(marker) && File.Exists(orig) &&
                        string.Equals(Sha1Hex(bundle), File.ReadAllText(marker).Trim(), StringComparison.OrdinalIgnoreCase);

            if (!gradient && !home && !friends)
            {
                if (ours)
                {
                    File.Copy(orig, bundle, true);
                    if (File.Exists(shaOrig)) File.Copy(shaOrig, sha, true);
                    File.Delete(marker);
                }
                return null;
            }

            var rules = new System.Collections.Generic.List<BundleRule>();
            if (gradient) rules.Add(new BundleRule
            {
                Name = "Legacy gradient",
                OldFile = "bundle-gradient-old.txt",
                NewFile = "bundle-gradient-new.txt",
                Existing = new Regex(@"panel:\{gradientAngle:'[^']*',gradientColorA:'[^']*',gradientColorB:'[^']*',borderRadius:o\.default\.isIrisEnabled")
            });
            if (home) rules.Add(new BundleRule
            {
                Name = "Home button",
                OldFile = "bundle-home-old.txt",
                NewFile = "bundle-home-new.txt",
                Existing = new Regex(@"title:I\.getLocalizedTitle\}\),\(0,n\.createPanelRecord\)\(\{actionButtons:\(0,R\.Set\)\(\['minimize','reset'\]\),id:'internal::Worlds',.*?return'Home'\}\}\)\],C=\[",
                                     RegexOptions.Singleline)
            });
            if (friends)
            {
                rules.Add(new BundleRule { Name = "Friends tabs: show People section", OldFile = "bundle-friends-people-old.txt", NewFile = "bundle-friends-people-new.txt" });
                rules.Add(new BundleRule { Name = "Friends tabs: menu height", OldFile = "bundle-friends-height-old.txt", NewFile = "bundle-friends-height-new.txt" });
            }

            string text = File.ReadAllText(ours ? orig : bundle);

            var failed = new System.Collections.Generic.List<string>();
            int applied = 0, already = 0;
            foreach (var r in rules)
            {
                r.Old = ReadRule(r.OldFile);
                r.New = ReadRule(r.NewFile);
                if (string.IsNullOrEmpty(r.Old) || string.IsNullOrEmpty(r.New))
                {
                    failed.Add(r.Name + ": the patch text (" + r.OldFile + " / " + r.NewFile + ") isn't built into the app");
                    continue;
                }

                if (text.Contains(r.New)) { already++; continue; }

                int n = CountOf(text, r.Old);
                if (n == 1) { text = text.Replace(r.Old, r.New); applied++; continue; }

                if (n == 0 && r.Existing != null)
                {
                    var ms = r.Existing.Matches(text);
                    if (ms.Count == 1)
                    {
                        text = text.Substring(0, ms[0].Index) + r.New + text.Substring(ms[0].Index + ms[0].Length);
                        applied++;
                        continue;
                    }
                }

                failed.Add(r.Name + ": found " + n + " matches (needs exactly 1), so it was skipped");
            }

            if (applied > 0)
            {
                if (!ours)
                {
                    File.Copy(bundle, orig, true);
                    if (File.Exists(sha)) File.Copy(sha, shaOrig, true);
                    if (File.Exists(marker)) File.Delete(marker);
                }

                var utf8 = new UTF8Encoding(false);
                File.WriteAllText(bundle, text, utf8);
                string hash = Sha1Hex(bundle);
                File.WriteAllText(sha, hash, utf8);
                File.WriteAllText(marker, hash, utf8);
            }

            if (failed.Count == 0) return null;
            return string.Join("\n", failed) +
                   (applied > 0 ? "\n\nThe other bundle patches were applied." : "\n\nreactnative.bundle was left unchanged.") +
                   "\nThis usually means a different Oculus version.";
        }
        static void ApplyFog(string root, Color fog)
        {
            string file = Path.Combine(root, FogTarget);
            if (!File.Exists(file))
                throw new FileNotFoundException("Fog shader file not found: " + file);

            Backup(file);

            string text = File.ReadAllText(file);
            var inv = CultureInfo.InvariantCulture;
            string rgb = string.Format(inv, "{0}, {1}, {2}",
                (fog.R / 255.0).ToString("0.######", inv),
                (fog.G / 255.0).ToString("0.######", inv),
                (fog.B / 255.0).ToString("0.######", inv));

            var re = new Regex(@"u_voidFogColor\s*=\s*\{[^}]+\};");
            if (!re.IsMatch(text))
                throw new InvalidDataException("u_voidFogColor not found in theVoidUniforms.glsl");

            string result = re.Replace(text, "u_voidFogColor = {" + rgb + "};");
            File.WriteAllText(file, result, new UTF8Encoding(false));
        }

        static void Replace(string target, string assetName)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            Backup(target);
            using (var src = Res.Open(assetName))
            using (var dst = File.Create(target))
                src.CopyTo(dst);
        }

        static void Backup(string target)
        {
            string b = target + ".orig";
            if (File.Exists(target) && !File.Exists(b)) File.Copy(target, b);
        }

        static void Restore(string target)
        {
            string b = target + ".orig";
            if (File.Exists(b)) File.Copy(b, target, true);
        }
    }
}

namespace OculusDashEnhancer
{
    public static class UserSettings
    {
        static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OculusDashEnhancer"); }
        }
        static string HomeFile { get { return Path.Combine(Dir, "home-exe.txt"); } }

        public static string HomeExe
        {
            get { try { return File.Exists(HomeFile) ? File.ReadAllText(HomeFile).Trim() : null; } catch { return null; } }
            set { try { Directory.CreateDirectory(Dir); File.WriteAllText(HomeFile, value ?? ""); } catch { } }
        }
    }
}