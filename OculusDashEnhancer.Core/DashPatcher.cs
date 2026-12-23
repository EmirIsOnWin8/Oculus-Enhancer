using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace OculusDashEnhancer.Core
{
    public sealed class PatchResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    public sealed class GridPresetDefinition
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public string PreviewPng { get; set; }
        public string SourceDds { get; set; }
        public string TargetDds { get; set; }
    }

    public sealed class DashPatcher
    {
        public const string DefaultTargetDds = "grid_plane_006.dds";
        public const string OrigTargetDds = "grid_plane_006.dds.orig";
        public const string BeltLogoFileName = "vrBelt_dash_infinity_color.png";
        public const string BundleFileName = "reactnative.bundle";
        public const string MasterBankFileName = "Master Bank.bank";
        public const string MasterStringsBankFileName = "Master Bank.strings.bank";

        static readonly string[] AmbienceWavNames =
        {
            "mus_void_ambisonic.wav",
            "GNux_Background_Loop_v2_ambix_1.wav"
        };

        static readonly string[] BankFileNames =
        {
            MasterBankFileName,
            MasterStringsBankFileName
        };

        public static readonly IReadOnlyList<GridPresetDefinition> GridPresets = new[]
        {
            new GridPresetDefinition { Key = "black-dotted", Label = "Black Dotted", PreviewPng = "Black-Dotted.png", SourceDds = "Black-Dotted.dds", TargetDds = DefaultTargetDds },
            new GridPresetDefinition { Key = "black-grid",   Label = "Black Grid",   PreviewPng = "Black-Grid.png",   SourceDds = "Black-Grid.dds",   TargetDds = DefaultTargetDds },
            new GridPresetDefinition { Key = "white-dotted", Label = "White Dotted", PreviewPng = "White-Dotted.png", SourceDds = "White-Dotted.dds", TargetDds = DefaultTargetDds },
            new GridPresetDefinition { Key = "white-grid",   Label = "White Grid",   PreviewPng = "White-Grid.png",   SourceDds = "White-Grid.dds",   TargetDds = DefaultTargetDds }
        };

        public PatchResult Apply(string dashRoot, PatchOptions options)
        {
            options = options ?? new PatchOptions();
            string root = !string.IsNullOrWhiteSpace(dashRoot) ? dashRoot : options.DashRoot;
            string resolvedDashRoot = ResolveDashRoot(root);

            if (string.IsNullOrWhiteSpace(resolvedDashRoot) || !Directory.Exists(resolvedDashRoot))
                return new PatchResult { Success = false, Message = "Oculus Dash directory not found." };

            string texturesFolder = ResolveTexturesFolder(resolvedDashRoot);
            string beltFolder = ResolveBeltFolder(resolvedDashRoot);
            string iconsFolder = ResolveIconsFolder(resolvedDashRoot);
            string backupFolder = Path.Combine(resolvedDashRoot, ".dash-enhancer-backups");
            Directory.CreateDirectory(backupFolder);

            Assembly assetAsm = Assembly.GetEntryAssembly() ?? Assembly.GetCallingAssembly();
            string assetsDir = ResolveAssetsDirectory(assetAsm);

            var applied = new List<string>();
            var skipped = new List<string>();

            // 1. Grid preset -> the_void\grid_plane_006.dds (preserving .orig)
            int idx = (options.GridPresetIndex >= 0 && options.GridPresetIndex < GridPresets.Count)
                ? options.GridPresetIndex
                : 0;
            if (ApplyGridPreset(assetAsm, texturesFolder, backupFolder, GridPresets[idx].Key, out string gridMsg) > 0)
                applied.Add("Grid");
            else
                skipped.Add(gridMsg);

            // 2. Classic Oculus logo on Dash bar
            if (options.RestoreOculusLogo)
            {
                if (ReplaceBeltLogo(assetAsm, beltFolder, resolvedDashRoot, backupFolder))
                    applied.Add("Logo");
                else
                    skipped.Add("Logo (OculusLogo.png not embedded or target missing)");
            }

            // 3. Legacy Dash icons
            if (options.RestoreClassicIcons)
            {
                int iconCount = ReplaceIconSet(assetAsm, iconsFolder, resolvedDashRoot, backupFolder);
                if (iconCount > 0) applied.Add($"Icons ({iconCount})");
                else skipped.Add("Icons (no oc_icon*.png or embedded icons)");
            }

            // 4. Mute / unmute Dash ambience WAVs + FMOD bank
            ApplyAmbienceMute(resolvedDashRoot, options.MuteDashAmbience, applied, skipped);

            // 5. reactnative.bundle patches
            if (options.RestoreHomeButton || options.RestoreLegacyGradient || options.RestoreFriendsSearch)
            {
                string bundlePath = ResolveBundlePath(resolvedDashRoot);
                if (bundlePath == null || !File.Exists(bundlePath))
                {
                    skipped.Add("Bundle (reactnative.bundle not found)");
                }
                else
                {
                    PatchBundle(bundlePath, backupFolder, assetsDir, assetAsm, options, applied, skipped);
                }
            }

            options.LastAppliedUtc = DateTime.UtcNow;

            string summary = "Applied: " + (applied.Count > 0 ? string.Join(", ", applied) : "none");
            if (skipped.Count > 0)
                summary += " | Skipped: " + string.Join("; ", skipped);

            return new PatchResult { Success = applied.Count > 0, Message = summary };
        }

        public PatchResult Restore(string dashRoot, PatchOptions options)
        {
            string root = !string.IsNullOrWhiteSpace(dashRoot) ? dashRoot : options?.DashRoot;
            string resolvedDashRoot = ResolveDashRoot(root);
            string backupFolder = Path.Combine(resolvedDashRoot ?? "", ".dash-enhancer-backups");
            int count = RestoreBackups(resolvedDashRoot, backupFolder, out string msg);
            return new PatchResult { Success = count > 0, Message = msg };
        }

        static string ResolveAssetsDirectory(Assembly asm)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string candidate = Path.Combine(baseDir, "Assets");
            if (Directory.Exists(candidate)) return candidate;

            string asmDir = Path.GetDirectoryName(asm?.Location ?? "");
            if (!string.IsNullOrWhiteSpace(asmDir))
            {
                candidate = Path.Combine(asmDir, "Assets");
                if (Directory.Exists(candidate)) return candidate;
            }
            return candidate;
        }

        static string ResolveDashRoot(string root)
        {
            if (string.IsNullOrWhiteSpace(root)) return root;
            string dashSub = Path.Combine(root, @"Support\oculus-dash");
            if (Directory.Exists(dashSub)) return dashSub;
            string oculusDashSub = Path.Combine(root, "oculus-dash");
            if (Directory.Exists(oculusDashSub)) return oculusDashSub;
            return root;
        }

        static string ResolveTexturesFolder(string dashRoot)
        {
            string voidFolder = Path.Combine(dashRoot, @"dash\assets\raw\textures\environment\the_void");
            if (Directory.Exists(voidFolder))
                return voidFolder;

            string nested = Path.Combine(dashRoot, @"dash\assets\raw\textures");
            return Directory.Exists(nested) ? nested : dashRoot;
        }

        static string ResolveBeltFolder(string dashRoot)
        {
            string belt = Path.Combine(dashRoot, @"dash\assets\raw\textures\belt");
            return Directory.Exists(belt) ? belt : ResolveTexturesFolder(dashRoot);
        }

        static string ResolveIconsFolder(string dashRoot)
        {
            string icons = Path.Combine(dashRoot, @"dash\data\js\assets\src\ocicon\assets");
            return Directory.Exists(icons) ? icons : dashRoot;
        }

        static string ResolveAudioAssetsFolder(string dashRoot)
        {
            return Path.Combine(dashRoot ?? "", @"dash\assets\raw\audio_dash\Assets");
        }

        static string ResolveAudioBankFolder(string dashRoot)
        {
            return Path.Combine(dashRoot ?? "", @"dash\assets\raw\audio_dash\Build\Desktop");
        }

        static string ResolveBundlePath(string dashRoot)
        {
            string[] candidates = new[]
            {
                Path.Combine(dashRoot ?? "", @"dash\data\js\assets\reactnative.bundle"),
                @"C:\Program Files\Oculus\Support\oculus-dash\dash\data\js\assets\reactnative.bundle"
            };

            foreach (string candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                    return candidate;
            }

            return FindFile(dashRoot, BundleFileName);
        }

        public int ApplyGridPreset(Assembly assetAssembly, string targetFolder, string backupFolder, string presetKey, out string statusMessage)
        {
            GridPresetDefinition preset = GridPresets.FirstOrDefault(p =>
                string.Equals(p.Key, presetKey, StringComparison.OrdinalIgnoreCase)) ?? GridPresets[0];

            byte[] ddsBytes = ReadEmbeddedResource(assetAssembly, preset.SourceDds);
            if (ddsBytes == null || ddsBytes.Length == 0)
            {
                statusMessage = $"Grid ({preset.SourceDds} not embedded)";
                return 0;
            }

            Directory.CreateDirectory(targetFolder);
            string dstPath = Path.Combine(targetFolder, DefaultTargetDds);
            string origPath = Path.Combine(targetFolder, OrigTargetDds);

            if (File.Exists(dstPath) && !File.Exists(origPath))
                File.Copy(dstPath, origPath, overwrite: false);

            if (File.Exists(dstPath))
                BackupOnce(dstPath, backupFolder);

            File.WriteAllBytes(dstPath, ddsBytes);
            statusMessage = $"Copied {preset.SourceDds} -> {dstPath}";
            return 1;
        }

        static bool ReplaceBeltLogo(Assembly asm, string beltFolder, string dashRoot, string backupFolder)
        {
            byte[] bytes = ReadEmbeddedResource(asm, "OculusLogo.png")
                        ?? ReadEmbeddedResource(asm, BeltLogoFileName);
            if (bytes == null || bytes.Length == 0) return false;

            string targetPath = Path.Combine(beltFolder, BeltLogoFileName);
            if (!File.Exists(targetPath))
                targetPath = FindFile(dashRoot, BeltLogoFileName) ?? targetPath;

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
            if (File.Exists(targetPath))
                BackupOnce(targetPath, backupFolder);

            File.WriteAllBytes(targetPath, bytes);
            return true;
        }

        static int ReplaceIconSet(Assembly asm, string iconsFolder, string dashRoot, string backupFolder)
        {
            string[] existingIcons;
            try
            {
                existingIcons = Directory.Exists(iconsFolder)
                    ? Directory.GetFiles(iconsFolder, "oc_icon*.png", SearchOption.TopDirectoryOnly)
                    : Array.Empty<string>();

                if (existingIcons.Length == 0)
                    existingIcons = Directory.GetFiles(dashRoot, "oc_icon*.png", SearchOption.AllDirectories);
            }
            catch { return 0; }

            int replaced = 0;
            foreach (string file in existingIcons)
            {
                byte[] bytes = ReadEmbeddedResource(asm, Path.GetFileName(file));
                if (bytes == null || bytes.Length == 0) continue;
                BackupOnce(file, backupFolder);
                File.WriteAllBytes(file, bytes);
                replaced++;
            }
            return replaced;
        }

        static void ApplyAmbienceMute(string dashRoot, bool mute, List<string> applied, List<string> skipped)
        {
            string audioDir = ResolveAudioAssetsFolder(dashRoot);
            string bankDir = ResolveAudioBankFolder(dashRoot);
            string vaultDir = Path.Combine(dashRoot ?? "", ".dash-enhancer-backups");
            Directory.CreateDirectory(vaultDir);

            int wavChanged = 0;
            int wavAlready = 0;

            foreach (string wavName in AmbienceWavNames)
            {
                string wav = Path.Combine(audioDir, wavName);
                string sideBak = wav + ".bak";
                string vaultBak = Path.Combine(vaultDir, wavName + ".bak");

                if (mute)
                {
                    if (File.Exists(wav) && !File.Exists(vaultBak))
                        File.Copy(wav, vaultBak, overwrite: true);

                    if (File.Exists(wav) && !File.Exists(sideBak))
                    {
                        File.Move(wav, sideBak);
                        wavChanged++;
                    }
                    else if (File.Exists(sideBak))
                    {
                        wavAlready++;
                    }
                }
                else
                {
                    if (File.Exists(sideBak) && !File.Exists(wav))
                    {
                        File.Move(sideBak, wav);
                        wavChanged++;
                    }
                    else if (File.Exists(vaultBak) && !File.Exists(wav))
                    {
                        File.Copy(vaultBak, wav, overwrite: true);
                        wavChanged++;
                    }
                    else if (File.Exists(wav))
                    {
                        wavAlready++;
                    }
                }
            }

            foreach (string bankName in BankFileNames)
            {
                string bankPath = Path.Combine(bankDir, bankName);
                string vaultBak = Path.Combine(vaultDir, bankName + ".bak");
                if (File.Exists(bankPath) && !File.Exists(vaultBak))
                    File.Copy(bankPath, vaultBak, overwrite: true);
            }

            string masterBank = Path.Combine(bankDir, MasterBankFileName);
            string masterOff = masterBank + ".off";
            string vaultMaster = Path.Combine(vaultDir, MasterBankFileName + ".bak");
            bool bankChanged = false;
            bool bankAlready = false;

            if (mute)
            {
                if (File.Exists(masterBank) && !File.Exists(masterOff))
                {
                    RunScCommand("stop", "OVRService");
                    try
                    {
                        File.Move(masterBank, masterOff);
                        bankChanged = true;
                    }
                    finally
                    {
                        RunScCommand("start", "OVRService");
                    }
                }
                else if (File.Exists(masterOff))
                {
                    bankAlready = true;
                }
            }
            else
            {
                if (File.Exists(masterOff) && !File.Exists(masterBank))
                {
                    RunScCommand("stop", "OVRService");
                    try
                    {
                        File.Move(masterOff, masterBank);
                        bankChanged = true;
                    }
                    finally
                    {
                        RunScCommand("start", "OVRService");
                    }
                }
                else if (File.Exists(vaultMaster) && !File.Exists(masterBank))
                {
                    RunScCommand("stop", "OVRService");
                    try
                    {
                        File.Copy(vaultMaster, masterBank, overwrite: true);
                        bankChanged = true;
                    }
                    finally
                    {
                        RunScCommand("start", "OVRService");
                    }
                }
                else if (File.Exists(masterBank))
                {
                    bankAlready = true;
                }
            }

            if (wavChanged > 0 || bankChanged)
                applied.Add(mute
                    ? $"MuteAmbience (wavs:{wavChanged}, bank:{(bankChanged ? 1 : 0)})"
                    : $"UnmuteAmbience (wavs:{wavChanged}, bank:{(bankChanged ? 1 : 0)})");
            else if (wavAlready > 0 || bankAlready)
                skipped.Add(mute ? "MuteAmbience (already muted)" : "UnmuteAmbience (already active)");
            else
                skipped.Add("MuteAmbience (no audio files found)");
        }

        static void RunScCommand(string verb, string serviceName)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = $"{verb} {serviceName}",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using (var p = Process.Start(psi))
                {
                    p?.WaitForExit(15000);
                }
            }
            catch { }
        }

        static void PatchBundle(
            string bundlePath,
            string backupFolder,
            string assetsDir,
            Assembly assetAsm,
            PatchOptions options,
            List<string> applied,
            List<string> skipped)
        {
            BackupOnce(bundlePath, backupFolder);

            string rawText = File.ReadAllText(bundlePath, Encoding.UTF8);
            bool usesCrLf = rawText.Contains("\r\n");
            string text = NormalizeLineEndings(rawText);
            bool changed = false;

            if (options.RestoreHomeButton)
            {
                string oldStr = NormalizeLineEndings(LoadAssetOrDefault(assetsDir, assetAsm, "bundle-home-old.txt",
                    "title:I.getLocalizedTitle})],C=["));
                string newStr = NormalizeLineEndings(LoadAssetOrDefault(assetsDir, assetAsm, "bundle-home-new.txt",
                    "title:I.getLocalizedTitle}),(0,n.createPanelRecord)({actionButtons:(0,R.Set)(['minimize','reset']),id:'internal::Worlds',isMinimized:!0,presentation:(0,n.InternalPresentationRecordClass)({component:function(){return null},type:'internal'}),icon:(0,n.InternalAppIconRecordClass)({type:'internalAppIcon',icon:(0,b.default)({name:'home',density:2,size:48})}),title:function(){return'Home'}})],C=["));

                int n = ReplaceLiteral(ref text, oldStr, newStr);
                if (n > 0) { changed = true; applied.Add($"HomeButton ({n})"); }
                else if (text.IndexOf("id:'internal::Worlds'", StringComparison.Ordinal) >= 0)
                    skipped.Add("HomeButton (already applied)");
                else
                    skipped.Add("HomeButton (pattern not found)");
            }

            if (options.RestoreLegacyGradient)
            {
                string oldStr = NormalizeLineEndings(LoadAssetOrDefault(assetsDir, assetAsm, "bundle-gradient-old.txt",
                    "panel:{backgroundColor:t.OCColors.panel,borderRadius:o.default.isIrisEnabled"));
                string newStr = NormalizeLineEndings(LoadAssetOrDefault(assetsDir, assetAsm, "bundle-gradient-new.txt",
                    "panel:{gradientAngle:'45',gradientColorA:'#323232',gradientColorB:'#0b0b0b',borderRadius:o.default.isIrisEnabled"));

                int n = ReplaceLiteral(ref text, oldStr, newStr);
                if (n > 0) { changed = true; applied.Add($"LegacyGradient ({n})"); }
                else if (text.IndexOf("gradientAngle:'45'", StringComparison.Ordinal) >= 0 ||
                         text.IndexOf("gradientColorA:'#323232'", StringComparison.Ordinal) >= 0)
                    skipped.Add("LegacyGradient (already applied)");
                else
                    skipped.Add("LegacyGradient (pattern not found)");
            }

            if (options.RestoreFriendsSearch)
            {
                string social = NormalizeLineEndings(LoadAssetOrDefault(assetsDir, assetAsm, "bundle-social-js.txt", null));
                int n = 0;
                string pNew = null;
                string hNew = null;

                if (!string.IsNullOrEmpty(social) &&
                    TryExtractSection(social, "===PEOPLE_OLD===", "===PEOPLE_NEW===", out string pOld) &&
                    TryExtractSection(social, "===PEOPLE_NEW===", "===HEIGHT_OLD===", out pNew))
                {
                    n += ReplaceLiteral(ref text, pOld.Trim(), pNew.Trim());
                }

                if (!string.IsNullOrEmpty(social) &&
                    TryExtractSection(social, "===HEIGHT_OLD===", "===HEIGHT_NEW===", out string hOld) &&
                    TryExtractSection(social, "===HEIGHT_NEW===", null, out hNew))
                {
                    n += ReplaceLiteral(ref text, hOld.Trim(), hNew.Trim());
                }

                if (n > 0) { changed = true; applied.Add($"FriendsSearch ({n})"); }
                else if ((!string.IsNullOrWhiteSpace(pNew) && text.IndexOf(pNew.Trim(), StringComparison.Ordinal) >= 0) ||
                         (!string.IsNullOrWhiteSpace(hNew) && text.IndexOf(hNew.Trim(), StringComparison.Ordinal) >= 0))
                    skipped.Add("FriendsSearch (already applied)");
                else
                    skipped.Add("FriendsSearch (pattern not found)");
            }

            if (changed)
            {
                string outputText = usesCrLf ? text.Replace("\n", "\r\n") : text;
                File.WriteAllText(bundlePath, outputText, new UTF8Encoding(false));
            }
        }

        static string NormalizeLineEndings(string value)
        {
            return value?.Replace("\r\n", "\n");
        }

        static int ReplaceLiteral(ref string text, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(oldValue) || newValue == null) return 0;
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(oldValue, idx, StringComparison.Ordinal)) >= 0)
            {
                text = text.Substring(0, idx) + newValue + text.Substring(idx + oldValue.Length);
                idx += newValue.Length;
                count++;
            }
            return count;
        }

        static bool TryExtractSection(string src, string startMarker, string endMarker, out string section)
        {
            section = null;
            int s = src.IndexOf(startMarker, StringComparison.Ordinal);
            if (s < 0) return false;
            s += startMarker.Length;

            int e = endMarker != null ? src.IndexOf(endMarker, s, StringComparison.Ordinal) : src.Length;
            if (e < 0) e = src.Length;

            section = src.Substring(s, e - s);
            return true;
        }

        static string LoadAssetOrDefault(string assetsDir, Assembly asm, string fileName, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(assetsDir))
            {
                string p = Path.Combine(assetsDir, fileName);
                if (File.Exists(p))
                    return File.ReadAllText(p, Encoding.UTF8).TrimEnd('\r', '\n');
            }

            byte[] embedded = ReadEmbeddedResource(asm, fileName);
            if (embedded != null && embedded.Length > 0)
                return Encoding.UTF8.GetString(embedded).TrimEnd('\r', '\n');

            return fallback;
        }

        public int RestoreBackups(string dashRoot, string backupFolder, out string statusMessage)
        {
            string texturesFolder = ResolveTexturesFolder(dashRoot);
            string audioFolder = ResolveAudioAssetsFolder(dashRoot);
            string bankFolder = ResolveAudioBankFolder(dashRoot);
            string origGrid = Path.Combine(texturesFolder, OrigTargetDds);
            string dstGrid = Path.Combine(texturesFolder, DefaultTargetDds);
            int count = 0;

            if (File.Exists(origGrid))
            {
                File.Copy(origGrid, dstGrid, overwrite: true);
                count++;
            }

            // Restore sidecar .bak WAVs and remove leftover Master Bank.bank.off
            foreach (string wavName in AmbienceWavNames)
            {
                string wav = Path.Combine(audioFolder, wavName);
                string sideBak = wav + ".bak";
                if (File.Exists(sideBak))
                {
                    File.Copy(sideBak, wav, overwrite: true);
                    count++;
                }
            }

            string masterBank = Path.Combine(bankFolder, MasterBankFileName);
            string masterOff = masterBank + ".off";
            if (File.Exists(masterOff))
            {
                RunScCommand("stop", "OVRService");
                try
                {
                    File.Copy(masterOff, masterBank, overwrite: true);
                    File.Delete(masterOff);
                    count++;
                }
                finally
                {
                    RunScCommand("start", "OVRService");
                }
            }

            if (string.IsNullOrWhiteSpace(backupFolder) || !Directory.Exists(backupFolder))
            {
                statusMessage = count > 0 ? $"Restored {count} backed-up file(s)." : "No backup folder found.";
                return count;
            }

            foreach (string bak in Directory.GetFiles(backupFolder, "*.bak", SearchOption.AllDirectories))
            {
                string originalName = Path.GetFileNameWithoutExtension(bak);
                string dest = null;

                if (string.Equals(originalName, DefaultTargetDds, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(origGrid)) continue;
                    dest = dstGrid;
                }
                else if (string.Equals(originalName, BeltLogoFileName, StringComparison.OrdinalIgnoreCase))
                    dest = Path.Combine(ResolveBeltFolder(dashRoot), originalName);
                else if (originalName.StartsWith("oc_icon", StringComparison.OrdinalIgnoreCase))
                    dest = Path.Combine(ResolveIconsFolder(dashRoot), originalName);
                else if (originalName.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                    dest = Path.Combine(texturesFolder, originalName);
                else if (originalName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    dest = Path.Combine(audioFolder, originalName);
                else if (originalName.EndsWith(".bank", StringComparison.OrdinalIgnoreCase))
                    dest = Path.Combine(bankFolder, originalName);
                else if (string.Equals(originalName, BundleFileName, StringComparison.OrdinalIgnoreCase))
                    dest = ResolveBundlePath(dashRoot);

                if (dest != null && Directory.Exists(Path.GetDirectoryName(dest)))
                {
                    File.Copy(bak, dest, overwrite: true);
                    count++;
                }
            }

            statusMessage = count > 0 ? $"Restored {count} backed-up file(s)." : "No backups to restore.";
            return count;
        }

        static void BackupOnce(string filePath, string backupFolder)
        {
            if (!File.Exists(filePath)) return;
            Directory.CreateDirectory(backupFolder);
            string bakPath = Path.Combine(backupFolder, Path.GetFileName(filePath) + ".bak");
            if (!File.Exists(bakPath))
                File.Copy(filePath, bakPath, overwrite: false);
        }

        static string FindFile(string root, string fileName)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
            try { return Directory.GetFiles(root, fileName, SearchOption.AllDirectories).FirstOrDefault(); }
            catch { return null; }
        }

        static byte[] ReadEmbeddedResource(Assembly asm, string suffix)
        {
            if (asm == null) return null;
            string match = asm.GetManifestResourceNames().FirstOrDefault(n =>
                n.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase) ||
                n.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, suffix, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;

            using (Stream s = asm.GetManifestResourceStream(match))
            using (var ms = new MemoryStream())
            {
                if (s == null) return null;
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }
    }
}
