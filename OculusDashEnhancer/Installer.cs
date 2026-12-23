using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OculusDashEnhancer
{
    public static class ReleaseInfo
    {
        public const string CurrentVersion = "2.0.4";
        public const string RepoOwner = "EmirIsOnWin8";
        public const string RepoName = "Oculus-Enhancer";
        public const string ReleasesApiUrl = "https://api.github.com/repos/EmirIsOnWin8/Oculus-Enhancer/releases?per_page=20";
        public const string ReleasesPageUrl = "https://github.com/EmirIsOnWin8/Oculus-Enhancer/releases";
    }

    public sealed class UpdateCheckResult
    {
        public bool UpdateRequired { get; set; }
        public bool IsPrerelease { get; set; }
        public string LatestTag { get; set; }
        public string ReleaseName { get; set; }
        public string HtmlUrl { get; set; }
        public string Error { get; set; }
    }

    public static class GitHubReleaseChecker
    {
        static GitHubReleaseChecker()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public static Version ParseVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var m = Regex.Match(raw.Trim(), @"(\d+(?:\.\d+){1,3})");
            if (!m.Success) return null;
            Version v;
            return Version.TryParse(m.Groups[1].Value, out v) ? v : null;
        }

        public static async Task<UpdateCheckResult> CheckForPreReleaseUpdateAsync(string currentVersion = ReleaseInfo.CurrentVersion)
        {
            var current = ParseVersion(currentVersion) ?? new Version(2, 0, 4, 0);
            var result = new UpdateCheckResult
            {
                LatestTag = currentVersion,
                HtmlUrl = ReleaseInfo.ReleasesPageUrl
            };

            try
            {
                string json = await Task.Run(() =>
                {
                    var req = (HttpWebRequest)WebRequest.Create(ReleaseInfo.ReleasesApiUrl);
                    req.UserAgent = "OculusDashEnhancer-Installer/" + currentVersion;
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        return reader.ReadToEnd();
                });

                var matches = Regex.Matches(
                    json,
                    "\"tag_name\"\\s*:\\s*\"(?<tag>[^\"]+)\".*?\"html_url\"\\s*:\\s*\"(?<url>[^\"]+)\".*?\"prerelease\"\\s*:\\s*(?<pre>true|false)",
                    RegexOptions.Singleline);

                Version bestVer = null;
                string bestTag = null;
                string bestUrl = ReleaseInfo.ReleasesPageUrl;
                bool bestPre = false;

                foreach (Match m in matches)
                {
                    string tag = m.Groups["tag"].Value;
                    string url = m.Groups["url"].Value;
                    bool isPre = string.Equals(m.Groups["pre"].Value, "true", StringComparison.OrdinalIgnoreCase);

                    Version v = ParseVersion(tag);
                    if (v == null) continue;

                    if (bestVer == null || v.CompareTo(bestVer) > 0 || (v.CompareTo(bestVer) == 0 && isPre && !bestPre))
                    {
                        bestVer = v;
                        bestTag = tag;
                        bestUrl = url;
                        bestPre = isPre;
                    }
                }

                if (bestVer != null && bestVer.CompareTo(current) > 0)
                {
                    result.UpdateRequired = true;
                    result.IsPrerelease = bestPre;
                    result.LatestTag = bestTag;
                    result.ReleaseName = bestPre ? (bestTag + " (Pre-release)") : bestTag;
                    result.HtmlUrl = string.IsNullOrWhiteSpace(bestUrl) ? ReleaseInfo.ReleasesPageUrl : bestUrl;
                }
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }

            return result;
        }
    }

    public static class ManagerDeployer
    {
        public static string InstallDirForDrive(string drive)
        {
            string d = string.IsNullOrWhiteSpace(drive) ? "C:" : drive.Trim().Substring(0, 2).ToUpperInvariant();
            return d + "\\OculusLinkManager";
        }

        static string FindPayloadSourceDir()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "Payload"),
                Path.Combine(baseDir, "Manager"),
                Path.Combine(baseDir, "OculusDashEnhancer.Manager"),
                baseDir
            };

            foreach (string dir in candidates)
            {
                if (File.Exists(Path.Combine(dir, "OculusDashEnhancer.Manager.exe")))
                    return dir;
            }
            return null;
        }

        static string ExtractEmbeddedPayloadToTemp()
        {
            var asm = Assembly.GetExecutingAssembly();
            string stageDir = Path.Combine(Path.GetTempPath(), "OculusDashEnhancer", "PayloadStage");

            string[] resources =
            {
                "Payload.OculusDashEnhancer.Manager.exe",
                "Payload.OculusDashEnhancer.Core.dll"
            };

            using (Stream mgrStream = asm.GetManifestResourceStream(resources[0]))
            {
                if (mgrStream == null) return null;
                Directory.CreateDirectory(stageDir);

                string mgrOut = Path.Combine(stageDir, "OculusDashEnhancer.Manager.exe");
                using (var fs = new FileStream(mgrOut, FileMode.Create, FileAccess.Write, FileShare.None))
                    mgrStream.CopyTo(fs);
            }

            using (Stream coreStream = asm.GetManifestResourceStream(resources[1]))
            {
                if (coreStream != null)
                {
                    string coreOut = Path.Combine(stageDir, "OculusDashEnhancer.Core.dll");
                    using (var fs = new FileStream(coreOut, FileMode.Create, FileAccess.Write, FileShare.None))
                        coreStream.CopyTo(fs);
                }
            }

            return stageDir;
        }

        public static string Install(string installDir, bool createStartMenuShortcut, IProgress<string> status, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(installDir))
                throw new ArgumentException("Install directory is required.", "installDir");

            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(installDir);

            string sourceDir = FindPayloadSourceDir() ?? ExtractEmbeddedPayloadToTemp();
            if (sourceDir == null)
                throw new FileNotFoundException(
                    "Could not find OculusDashEnhancer.Manager.exe in embedded resources, Payload\\, Manager\\, or next to the installer.");

            if (status != null) status.Report("Copying Oculus Link Manager binaries...");

            string[] requiredFiles =
            {
                "OculusDashEnhancer.Manager.exe",
                "OculusDashEnhancer.Core.dll"
            };

            foreach (string file in requiredFiles)
            {
                ct.ThrowIfCancellationRequested();
                string src = Path.Combine(sourceDir, file);
                if (!File.Exists(src))
                    throw new FileNotFoundException("Missing required manager payload file: " + file, src);
                File.Copy(src, Path.Combine(installDir, file), true);
            }

            foreach (string file in Directory.GetFiles(sourceDir))
            {
                ct.ThrowIfCancellationRequested();
                string name = Path.GetFileName(file);
                if (name.Equals("OculusDashEnhancer.exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(".vshost.exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (requiredFiles.Any(r => r.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;

                if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".config", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(file, Path.Combine(installDir, name), true);
                }
            }

            string payloadAssets = Path.Combine(sourceDir, "Assets");
            if (Directory.Exists(payloadAssets))
            {
                if (status != null) status.Report("Copying manager assets...");
                CopyDirectoryRecursive(payloadAssets, Path.Combine(installDir, "Assets"), ct);
            }

            string managerExe = Path.Combine(installDir, "OculusDashEnhancer.Manager.exe");
            UserSettings.ManagerExe = managerExe;

            if (createStartMenuShortcut)
            {
                if (status != null) status.Report("Creating Start Menu shortcut...");
                string lnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                    "Oculus Link Manager.lnk");
                CreateShortcut(lnk, managerExe, "Oculus Link Manager");
            }

            if (status != null) status.Report("Oculus Link Manager installed.");
            return managerExe;
        }

        static void CreateShortcut(string lnkPath, string target, string description)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { description });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            }
            catch { }
        }

        static void CopyDirectoryRecursive(string srcDir, string dstDir, CancellationToken ct)
        {
            Directory.CreateDirectory(dstDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                ct.ThrowIfCancellationRequested();
                File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), true);
            }
            foreach (string dir in Directory.GetDirectories(srcDir))
            {
                ct.ThrowIfCancellationRequested();
                CopyDirectoryRecursive(dir, Path.Combine(dstDir, Path.GetFileName(dir)), ct);
            }
        }
    }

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

        public static Image LoadImage(string fileName)
        {
            using (var s = Open(fileName))
            using (var img = Image.FromStream(s))
                return new Bitmap(img);
        }
    }

    public static class UserSettings
    {
        static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OculusDashEnhancer"); }
        }
        static string HomeFile { get { return Path.Combine(Dir, "home-exe.txt"); } }
        static string ManagerFile { get { return Path.Combine(Dir, "manager-exe.txt"); } }

        public static string HomeExe
        {
            get { try { return File.Exists(HomeFile) ? File.ReadAllText(HomeFile).Trim() : null; } catch { return null; } }
            set { try { Directory.CreateDirectory(Dir); File.WriteAllText(HomeFile, value ?? ""); } catch { } }
        }

        public static string ManagerExe
        {
            get { try { return File.Exists(ManagerFile) ? File.ReadAllText(ManagerFile).Trim() : null; } catch { return null; } }
            set { try { Directory.CreateDirectory(Dir); File.WriteAllText(ManagerFile, value ?? ""); } catch { } }
        }
    }
}
