using DTMAPI.Abstractions;
using Samples.LegacyConfig;

namespace DtmApiMod
{
    public sealed class ModEntry : DtmMod
    {
        public override void Entry(IDtmHelper helper)
        {
            Settings settings = LegacySettings.Load(helper.Config, helper.ModManifest);
            helper.Monitor.Log("Config example: enabled=" + settings.Enabled + "; tool=" + settings.ToolEnabled + "; fill=" + settings.FillEnabled);
        }
    }
}
