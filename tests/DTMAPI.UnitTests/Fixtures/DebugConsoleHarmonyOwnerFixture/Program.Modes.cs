using System;
using System.Collections.Generic;
using DTMAPI.Abstractions;
using DTMAPI.Core.Manifesting;
using DTMAPI.DebugConsole;
using DolocTown.GameData;

namespace DTMAPI.DebugConsoleHarmonyOwnerFixture
{
    internal static partial class Program
    {

        private static void SessionModesRespectNativeOwners()
        {
            CleanupAll();
            DebugConsoleHookInstaller.Install(NullMonitor.Instance);
            DolocAPI.archiveHandle = new ArchiveDataHandle();
            DolocAPI.timeScaleManager = new DolocTown.TimeScaleManager();
            ConsoleModes.BeforeLoad = ConsoleModes.Reset;
            try
            {
                var data = DolocAPI.archiveHandle.farmData.agentData;
                ConsoleModes.SetGod(true);
                Assert(data.health == 100 && data.energy == 200 && data.spirit == 300,
                    "God enable must immediately fill all three current maxima.");
                Assert(ArchiveOperationGlobal._CostHealth(DolocAPI.archiveHandle, 500) == 100, "Health cost escaped god protection.");
                Assert(ArchiveOperationGlobal._CostEnergy(DolocAPI.archiveHandle, 500), "God energy use must succeed.");
                ArchiveOperationGlobal._CostEnergyNoProtect(DolocAPI.archiveHandle, 500);
                data.Tick(); data.AddSpirit(-1000);
                Assert(data.health == 100 && data.energy == 200 && data.spirit == 300, "Native consumption escaped one of the three locks.");
                data.MaxHealth = 130; data.MaxEnergy = 230; data.MaxSpirit = 330;
                ConsoleModes.FillVitals();
                Assert(data.health == 130 && data.energy == 230 && data.spirit == 330, "God must follow current maxima.");
                ConsoleModes.SetGod(false);
                Assert(data.health == 130 && data.energy == 230 && data.spirit == 330,
                    "God disable restored an obsolete snapshot.");
                ArchiveOperationGlobal._CostHealth(DolocAPI.archiveHandle, 5);
                ArchiveOperationGlobal._CostEnergy(DolocAPI.archiveHandle, 6); data.Tick();
                Assert(data.health == 125 && data.energy == 224 && data.spirit == 329, "Native consumption did not resume after god disable.");
                Console.WriteLine("PASS current-max fill, health/energy/spirit native hooks, unlock without rollback");

                var manager = DolocAPI.timeScaleManager;
                ConsoleModes.SetTime(4);
                manager.SetTimeScale(.5f);
                ConsoleModes.Reset();
                Assert(manager.Value == .5f, "A later native time change must survive.");
                ConsoleModes.SetTime(7);
                ConsoleModes.SetGod(true);
                ConsoleModes.Speed = 3;
                DolocAPI.LoadGame(9);
                Assert(manager.Value == 1 && !ConsoleModes.God && ConsoleModes.Speed == 1, "Load did not reset modes.");
                DolocAPI.gameLoop.IsPaused = true;
                Assert(!ConsoleModes.SetTime(4) && manager.Value == 1, "Native pause must survive.");
            }
            finally
            {
                DolocAPI.gameLoop.IsPaused = false;
                CleanupAll();
            }
        }
    }
}
