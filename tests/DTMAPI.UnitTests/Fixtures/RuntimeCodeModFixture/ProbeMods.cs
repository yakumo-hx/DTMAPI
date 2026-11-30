using DTMAPI.Abstractions;
using System;
using System.IO;

namespace DTMAPI.UnitTests;

public static class RuntimeCodeModProbeContracts
{
    public const string AtomicCheckpointParticipantProviderId = "DTMAPI.Tests.AtomicCheckpointParticipant";
}

public interface IUnitProbeApi
{
    string Owner { get; }
}

public sealed class UnitProbeApi : IUnitProbeApi
{
    public UnitProbeApi(string owner) => Owner = owner;

    public string Owner { get; }
}

public interface IAtomicCheckpointParticipantApi
{
    void RegisterOwner(string ownerId);
}

public sealed class HotLoadProbeConfig
{
    public bool Enabled { get; set; } = true;
}

public sealed class HotLoadProbeMod : DtmMod
{
    public override void Entry(IDtmHelper helper)
    {
        helper.ModRegistry.RegisterApi<IUnitProbeApi>(new UnitProbeApi(helper.ModManifest.UniqueID));
        helper.Events.GameLoop.UpdateTicked += (_, _) => { };
        helper.Input.RegisterKeybind("F12", "F12");

        string configPath = helper.Config.GetConfigPath(helper.ModManifest);
        string dir = Path.GetDirectoryName(configPath) ?? string.Empty;
        Directory.CreateDirectory(dir);
        string marker = Path.Combine(dir, helper.ModManifest.UniqueID + ".hotload.txt");
        int count = File.Exists(marker) && int.TryParse(File.ReadAllText(marker), out int existing) ? existing : 0;
        File.WriteAllText(marker, (count + 1).ToString());

        IDtmConfigMenuApi? menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
        if (menu != null)
        {
            menu.Register(helper.ModManifest, () => { }, () => { });
            menu.AddParagraph(helper.ModManifest, () => "Hot-load probe config page.");
        }
    }
}

public sealed class AtomicOwnerProbeMod : DtmMod, IDisposable
{
    public static int ConstructorCount;
    public static int EntryCount;
    public static Action<IDtmHelper>? EntryObserved;
    public static int DisposeCount;
    public static Action<string>? Disposed;
    private string ownerId = "";
    public static int DisposeFailuresRemaining;

    public AtomicOwnerProbeMod()
    {
        ConstructorCount++;
    }

    public override void Entry(IDtmHelper helper)
    {
        EntryCount++;
        ownerId = helper.ModManifest.UniqueID;
        EntryObserved?.Invoke(helper);
        helper.Events.GameLoop.UpdateTicked += (_, _) => { };
        helper.Input.RegisterKeybind("F12", "F12");
        helper.ModRegistry.RegisterApi<IUnitProbeApi>(new UnitProbeApi(helper.ModManifest.UniqueID));
        helper.ModRegistry
            .GetApi<IAtomicCheckpointParticipantApi>(RuntimeCodeModProbeContracts.AtomicCheckpointParticipantProviderId)
            ?.RegisterOwner(helper.ModManifest.UniqueID);
        IDtmConfigMenuApi? menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
        if (menu != null)
        {
            menu.Register(helper.ModManifest, () => { }, () => { });
            menu.AddParagraph(helper.ModManifest, () => "Atomic owner probe.");
        }
    }

    public void Dispose()
    {
        DisposeCount++;
        Disposed?.Invoke(ownerId);
        if (DisposeFailuresRemaining > 0)
        {
            DisposeFailuresRemaining--;
            throw new InvalidOperationException("atomic-owner-dispose-probe");
        }
    }


}

public sealed class ThrowingEntryProbeMod : DtmMod
{
    public override void Entry(IDtmHelper helper)
    {
        throw new InvalidOperationException("throwing-entry-probe");
    }
}

public sealed class ThrowAfterRegisterProbeMod : DtmMod
{
    public static int UpdateCalls;

    public override void Entry(IDtmHelper helper)
    {
        UpdateCalls = 0;
        helper.Events.GameLoop.UpdateTicked += (_, _) => UpdateCalls++;
        helper.Input.RegisterKeybind("F11", "F11");
        helper.ModRegistry.RegisterApi<IUnitProbeApi>(new UnitProbeApi(helper.ModManifest.UniqueID));

        IDtmConfigMenuApi? menu = helper.ModRegistry.GetApi<IDtmConfigMenuApi>("DTMAPI.ModConfigMenu");
        if (menu != null)
        {
            menu.Register(helper.ModManifest, () => { }, () => { });
            menu.AddParagraph(helper.ModManifest, () => "This page must be removed after Entry failure.");
        }

        throw new InvalidOperationException("throw-after-register-probe");
    }
}

public sealed class MonitorErrorProbeMod : DtmMod
{
    public override void Entry(IDtmHelper helper)
    {
        helper.Monitor.Log("monitor-error-probe caught internal failure", LogLevel.Error);
    }
}

public sealed class ApiOwnerProbeMod : DtmMod
{
    public override void Entry(IDtmHelper helper)
    {
        helper.ModRegistry.RegisterApi<IUnitProbeApi>(new UnitProbeApi(helper.ModManifest.UniqueID));
    }
}
