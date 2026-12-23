using System;

namespace OculusDashEnhancer.Core
{
    public sealed class PatchOptions
    {
        public string DashRoot { get; set; }
        public string OculusRoot { get; set; }
        public string OculusDashRoot { get; set; }

        public string GridPreset { get; set; }
        public string GridName { get; set; }
        public int GridPresetIndex { get; set; }

        public bool EnableCustomGradients { get; set; } = true;
        public bool EnableAmbience { get; set; } = true;
        public string FogColorHex { get; set; } = "#000000";

        public bool RestoreOculusLogo { get; set; } = true;
        public bool OculusLogo { get; set; } = true;

        public bool RestoreClassicIcons { get; set; }
        public bool ClassicIcons { get; set; }

        public bool RestoreLegacyGradient { get; set; }
        public bool LegacyGradient { get; set; }

        public bool MuteDashAmbience { get; set; }
        public bool MuteAmbience { get; set; }

        public bool RestoreHomeButton { get; set; }
        public bool HomeButton { get; set; }

        public bool RestoreFriendsSearch { get; set; }
        public bool FriendsSearch { get; set; }

        public DateTime? LastAppliedUtc { get; set; }
    }
}
