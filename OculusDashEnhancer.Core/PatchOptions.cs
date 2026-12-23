using System;

namespace OculusDashEnhancer.Core
{
    public sealed class PatchOptions
    {
        public string DashRoot { get; set; }
        public int GridPresetIndex { get; set; }
        public bool EnableCustomGradients { get; set; } = true;
        public bool EnableAmbience { get; set; } = true;
        public string FogColorHex { get; set; } = "#000000";
        public DateTime? LastAppliedUtc { get; set; }
    }
}