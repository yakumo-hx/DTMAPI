using DTMAPI.Abstractions;
using Samples.OwnedCleanup;

namespace DtmApiMod
{
    public sealed class ModEntry : DtmMod
    {
        public override void Entry(IDtmHelper helper)
        {
            var demo = new CleanupDemo(helper.GetRequiredService<IDtmOwnedResources>("0.6.2", "0.6.2"));
            helper.Monitor.Log("Cleanup example ready.");
            var commands = helper.GetRequiredService<IDtmCommands>("0.6.2", "0.6.2");
            commands.Register("close", c => c.WriteLine(demo.Close()), description: "Close both resources; one restoration fails once.");
            commands.Register("retry", c => c.WriteLine(demo.Close()), description: "Retry the failed restoration.");
            helper.Input.RegisterKeybind("close", "F9", DtmInputScope.Title);
            helper.Events.Input.KeybindPressed += (_, e) =>
            {
                if (e.OwnerId == helper.ModManifest.UniqueID && e.KeybindId == "close")
                    helper.Monitor.Log(demo.Close());
            };
            helper.Events.GameLoop.ReturnedToTitle += (_, __) => helper.Monitor.Log(demo.Close());
        }
    }
}
