using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace OculusDashEnhancer.Core
{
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

        public static readonly IReadOnlyList<GridPresetDefinition> GridPresets = new[]
        {
            new GridPresetDefinition
            {
                Key = "black-dotted",
                Label = "Black Dotted",
                PreviewPng = "Black-Dotted.png",
                SourceDds = "Black-Dotted.dds",
                TargetDds = DefaultTargetDds
            },
            new GridPresetDefinition
            {
                Key = "black-grid",
                Label = "Black Grid",
                PreviewPng = "Black-Grid.png",
                SourceDds = "Black-Grid.dds",
                TargetDds = DefaultTargetDds
            },
            new GridPresetDefinition
            {
                Key = "white-dotted",
                Label = "White Dotted",
                PreviewPng = "White-Dotted.png",
                SourceDds = "White-Dotted.dds",
                TargetDds = DefaultTargetDds
            },
            new GridPresetDefinition
            {
                Key = "white-grid",
                Label = "White Grid",
                PreviewPng = "White-Grid.png",
                SourceDds = "White-Grid.dds",
                TargetDds = DefaultTargetDds
            }
        };

        public string Apply(string dashRoot, PatchOptions options)
        {
            if (string.IsNullOrWhiteSpace(dashRoot))
                throw new ArgumentException("Oculus Dash root path is not set.", nameof(dashRoot));

            string targetFolder = ResolveTexturesFolder(dashRoot);
            string backupFolder = Path.Combine(dashRoot, ".dash-enhancer-backups");

            int index = options != null ? options.GridPresetIndex : 0;
            if (index < 0 || index >= GridPresets.Count) index = 0;

            string presetKey = GridPresets[index].Key;
            Assembly assetAsm = Assembly.GetEntryAssembly() ?? Assembly.GetCallingAssembly();

            string status;
            int replaced = ApplyGridPreset(assetAsm, targetFolder, backupFolder, presetKey, out status);
            if (replaced == 0)
                throw new InvalidOperationException(status);

            return status;
        }

        public string Restore(string dashRoot, PatchOptions options)
        {
            if (string.IsNullOrWhiteSpace(dashRoot))
                throw new ArgumentException("Oculus Dash root path is not set.", nameof(dashRoot));

            string targetFolder = ResolveTexturesFolder(dashRoot);
            string backupFolder = Path.Combine(dashRoot, ".dash-enhancer-backups");

            string status;
            RestoreBackups(targetFolder, backupFolder, out status);
            return status;
        }

        static string ResolveTexturesFolder(string dashRoot)
        {
            string nested = Path.Combine(dashRoot, @"dash\assets\raw\textures");
            if (Directory.Exists(nested))
                return nested;
            return dashRoot;
        }

        public int ApplyGridPreset(
            Assembly assetAssembly,
            string targetFolder,
            string backupFolder,
            string presetKey,
            out string statusMessage)
        {
            if (string.IsNullOrWhiteSpace(targetFolder))
                throw new ArgumentException("Target replacement folder is not set.");

            GridPresetDefinition preset = GridPresets.FirstOrDefault(p =>
                string.Equals(p.Key, presetKey, StringComparison.OrdinalIgnoreCase)) ?? GridPresets[0];

            byte[] ddsBytes = ReadEmbeddedResource(assetAssembly, preset.SourceDds);
            if (ddsBytes == null || ddsBytes.Length == 0)
            {
                statusMessage = $"Missing embedded resource: {preset.SourceDds}";
                return 0;
            }

            Directory.CreateDirectory(targetFolder);
            if (!string.IsNullOrWhiteSpace(backupFolder))
                Directory.CreateDirectory(backupFolder);

            string targetName = ResolveExistingOrDefaultTargetName(targetFolder, preset.TargetDds);
            string dstPath = Path.Combine(targetFolder, targetName);

            if (File.Exists(dstPath) && !string.IsNullOrWhiteSpace(backupFolder))
            {
                string bakPath = Path.Combine(backupFolder, targetName + ".bak");
                File.Copy(dstPath, bakPath, overwrite: true);
            }

            File.WriteAllBytes(dstPath, ddsBytes);
            statusMessage = $"Replaced {targetName} with {preset.SourceDds} in {targetFolder}";
            return 1;
        }

        public int RestoreBackups(string targetFolder, string backupFolder, out string statusMessage)
        {
            if (string.IsNullOrWhiteSpace(targetFolder) || !Directory.Exists(backupFolder))
            {
                statusMessage = "No backup folder found.";
                return 0;
            }

            int count = 0;
            foreach (string bak in Directory.GetFiles(backupFolder, "*.bak"))
            {
                string targetName = Path.GetFileNameWithoutExtension(bak);
                File.Copy(bak, Path.Combine(targetFolder, targetName), overwrite: true);
                count++;
            }

            statusMessage = count > 0 ? $"Restored {count} backup file(s)." : "No .bak files to restore.";
            return count;
        }

        static string ResolveExistingOrDefaultTargetName(string targetFolder, string preferredName)
        {
            string preferredPath = Path.Combine(targetFolder, preferredName);
            if (File.Exists(preferredPath))
                return preferredName;

            string alt = Directory.EnumerateFiles(targetFolder, "*0006*.dds", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .FirstOrDefault();

            return alt ?? preferredName;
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
