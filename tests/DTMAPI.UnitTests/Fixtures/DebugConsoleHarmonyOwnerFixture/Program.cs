using System;
using System.IO;
using System.Linq;
using System.Reflection;
using DTMAPI.Core.Runtime;
using DTMAPI.DebugConsole;
using DTMAPI.ModConfigMenu;
using HarmonyLib;

namespace DTMAPI.DebugConsoleHarmonyOwnerFixture
{
    internal static partial class Program
    {
        private const string ProductOwner =
            "DTMAPI.DebugConsoleMod.Native";

        private static int Main(string[] args)
        {
            try
            {
                _ = typeof(DolocTown.AgentControllerState);

                MovementMultiplierOnlyAffectsPlayer();
                PlatformPatcherCallsHarmonyDirectly();
                PlatformCleanupUsesPatchAssemblies();
                PlatformCleanupPreservesReentrantContributions();
                SessionModesRespectNativeOwners();
                Console.WriteLine(
                    "DebugConsoleHarmonyOwnerFixture: OK");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                Cleanup(ProductOwner);
                return 1;
            }
        }

        private static void
            MovementMultiplierOnlyAffectsPlayer()
        {
            CleanupAll();
            DebugConsoleHookInstaller.Install(DTMAPI.Abstractions.NullMonitor.Instance);
            var player = new DolocTown.BodyController
            {
                NativeMoveSpeed = 10f,
                MoveScaler = 0.35f
            };
            var npc = new DolocTown.BodyController
            {
                NativeMoveSpeed = 7f,
                MoveScaler = 0.8f
            };
            DolocAPI.agent = player;
            ConsoleModes.Speed = 2;
            Assert(
                Math.Abs(player.MoveSpeed - 20f) < 0.0001f &&
                Math.Abs(npc.MoveSpeed - 7f) < 0.0001f &&
                Math.Abs(player.MoveScaler - 0.35f) < 0.0001f,
                "Product final-speed multiplier did not affect only the player while preserving native MoveScaler.");
            player.NativeMoveSpeed = 12.5f;
            Assert(
                Math.Abs(player.MoveSpeed - 25f) < 0.0001f,
                "Product multiplier must compose with a later native/Buff speed change.");
            ConsoleModes.Reset();
            Assert(
                Math.Abs(player.MoveSpeed - 12.5f) < 0.0001f &&
                Math.Abs(player.MoveScaler - 0.35f) < 0.0001f,
                "Product movement reset must remove only its final-speed factor.");
            Cleanup(ProductOwner);
        }

        private static DtmApiRuntime CreateRuntime()
        {
            string sessionRoot = Environment.GetEnvironmentVariable(
                "DTMAPI_TEST_SESSION_ROOT") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(sessionRoot))
            {
                throw new InvalidOperationException(
                    "DebugConsoleHarmonyOwnerFixture requires the parent DTMAPI managed test session root.");
            }
            string root = Path.Combine(
                Path.GetFullPath(sessionRoot),
                "DebugConsoleHarmonyOwnerFixture",
                System.Diagnostics.Process.GetCurrentProcess().Id.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(root);
            ConstructorInfo constructor = typeof(DtmApiRuntime).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(candidate => candidate.GetParameters().Length == 3);
            return (DtmApiRuntime)constructor.Invoke(new object[] { new FakeHost(root), new ConfigMenuRegistry(), CreatePatchCleanup() });
        }

        private static void CleanupAll()
        {
            Cleanup(ProductOwner);
            DebugConsoleInputGate.ModalOpen = DebugConsoleInputGate.NativeInputDrainActive = false;
            ConsoleModes.Reset();
            ConsoleModes.BeforeLoad = null;
        }

        private static void Cleanup(string owner) =>
            Harmony.UnpatchID(owner);

        private static void Assert(
            bool condition,
            string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private sealed class FakeHost : IRuntimeHost
        {
            internal FakeHost(string gamePath)
            {
                GamePath = gamePath;
                PluginPath = Path.Combine(
                    gamePath,
                    "BepInEx",
                    "plugins");
            }

            public string GamePath { get; }
            public string PluginPath { get; }
            public string HostName => "DebugConsoleFixture";
            public void Log(string message)
            {
            }

            public void LogWarning(string message)
            {
            }

            public void LogError(
                string message,
                Exception? exception = null)
            {
            }
        }
    }
}
