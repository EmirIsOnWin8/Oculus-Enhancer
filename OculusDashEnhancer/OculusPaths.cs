using System;
using System.IO;
using Microsoft.Win32;

namespace OculusDashEnhancer
{
    public static class OculusPaths
    {
        public static string ResolveDashRoot()
        {
            string[] registryKeys =
            {
                @"SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus",
                @"SOFTWARE\Oculus VR, LLC\Oculus"
            };

            foreach (string keyPath in registryKeys)
            {
                try
                {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(keyPath))
                    {
                        string baseDir = key?.GetValue("BaseDir") as string;
                        if (!string.IsNullOrWhiteSpace(baseDir))
                        {
                            string candidate = Path.Combine(baseDir.Trim(), "Support", "oculus-dash");
                            if (Directory.Exists(candidate))
                                return candidate;
                        }
                    }
                }
                catch { }
            }

            foreach (DriveInfo di in DriveInfo.GetDrives())
            {
                if (!di.IsReady) continue;
                string candidate = Path.Combine(di.Name, "Program Files", "Oculus", "Support", "oculus-dash");
                if (Directory.Exists(candidate))
                    return candidate;
            }

            return @"C:\Program Files\Oculus\Support\oculus-dash";
        }
    }
}