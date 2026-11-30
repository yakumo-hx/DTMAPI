using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using DTMAPI.Abstractions;
using DTMAPI.Core.Diagnostics;
using DTMAPI.Core.Logging;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;
using DTMAPI.GameBridge.DolocTown;
using DTMAPI.ModConfigMenu;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {

        private static void ShutdownDisposesModsOnceInReverseLoadOrder()
        {
            string? previousRoot = UseTempPersistentRoot();
            try
            {
                string dir = NewTempGameDir();
                WriteAtomicProbePackage(dir, "Test.Provider", "");
                WriteAtomicProbePackage(dir, "Test.Consumer", ", \"Dependencies\": [{\"UniqueID\":\"Test.Provider\"}]");
                var runtime = new DtmApiRuntime(new FakeHost(dir));
                var disposed = new List<string>();
                AtomicOwnerProbeMod.Disposed = disposed.Add;
                runtime.Start(string.Empty);
                AtomicOwnerProbeMod.DisposeFailuresRemaining = 1;
                runtime.NotifyRuntimeShutdown();
                runtime.NotifyRuntimeShutdown();
                Assert(disposed.SequenceEqual(new[] { "Test.Consumer", "Test.Provider" }), "Each Mod is disposed once, even if the first disposal throws.");
            }
            finally
            {
                AtomicOwnerProbeMod.Disposed = null;
                AtomicOwnerProbeMod.DisposeFailuresRemaining = 0;
                RestorePersistentRoot(previousRoot);
            }
        }
    }
}
