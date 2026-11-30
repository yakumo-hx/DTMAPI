using DTMAPI.Abstractions;

namespace DTMAPI.StrongPlantingGun
{
    public sealed class ModEntry : DtmMod
    {
        private IDtmHelper helper = null!;
        private StrongPlantingGunConfig config = null!;

        public override void Entry(IDtmHelper helper)
        {
            this.helper = helper;
            config = helper.ReadConfig<StrongPlantingGunConfig>();
            config.Range = StrongPlantingGunConfig.Normalize(config.Range);
            var context = helper.GetRequiredService<IDtmRuntimeContext>("0.7.0", "0.7.0");
            FarmingGun.Install(context, helper.Monitor, (int)config.Range);
            RegisterConfigMenu();
        }

        private void RegisterConfigMenu()
        {
            IDtmConfigMenuApi? menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
            if (menu == null) return;
            menu.Register(helper.ModManifest, () => config = new StrongPlantingGunConfig(), SaveConfig);
            menu.SetDisplayName(helper.ModManifest, () => T("mod.name", "DTMAPI Strong Farming Gun"));
            menu.AddNumberOption(helper.ModManifest,
                () => T("config.range.name", "Range"),
                () => T("config.range.tooltip", "Square side length, 7–15 tiles (default 7)."),
                () => config.Range, value => config.Range = value,
                StrongPlantingGunConfig.DefaultRange, StrongPlantingGunConfig.MaximumRange, 1);
        }

        private void SaveConfig()
        {
            config.Range = StrongPlantingGunConfig.Normalize(config.Range);
            helper.WriteConfig(config);
            FarmingGun.SetRange((int)config.Range);
        }

        private string T(string key, string fallback) => helper.Translation.Get(key, fallback);
    }
}
