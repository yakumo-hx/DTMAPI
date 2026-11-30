using global::DTMAPI.Abstractions;

namespace DTMAPI.MoreSaves
{
    public sealed class ModEntry : DtmMod
    {
        public override void Entry(IDtmHelper helper)
        {
            new MoreSavesPagingRuntime(helper.Monitor, (key, fallback) => helper.Translation.Get(key, fallback)).Install();
        }
    }
}
