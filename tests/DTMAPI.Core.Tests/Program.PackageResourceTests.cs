using DTMAPI.Abstractions.Internal;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using DTMAPI.Abstractions;
using DTMAPI.Core.Manifesting;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;
using DTMAPI.Internal.Authoring;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void ModResourcesUseIndependentSnapshotsAndOwnerPaths()
        {
            string root = NewTempGameDir();
            File.WriteAllBytes(Path.Combine(root, "image.png"), new byte[] { 1, 2, 3 });
            bool alive = true;
            var resources = new ModResourceService(root, () => { if (!alive) throw new ObjectDisposedException("A"); });
            var bounded = resources.Reference("image.png");
            Assert(bounded.GetLength().Status == PackageFileStatus.Found && bounded.GetLength().Value == 3, "Opaque references expose length without returning a physical path or media array.");
            Assert(bounded.ReadBytes(2).Status == PackageFileStatus.IoError, "A caller's smaller budget is enforced before allocation.");
            byte[] original = resources.ReadBytes("image.png").Value!;
            original[0] = 9;
            Assert(resources.ReadBytes("image.png").Value![0] == 1, "Caller mutation must not change a later snapshot.");
            File.WriteAllBytes(Path.Combine(root, "image.png"), new byte[] { 4 });
            Assert(resources.ReadBytes("image.png").Value!.SequenceEqual(new byte[] { 4 }) && original[1] == 2, "New requests see changed bytes; retained snapshots stay caller-owned.");
            Assert(resources.ReadBytes("missing").Status == PackageFileStatus.Missing, "Missing resources remain distinct.");
            AssertThrows<ArgumentException>(() => resources.ReadBytes("../outside"), "Traversal must fail.");
            AssertThrows<ArgumentException>(() => resources.ReadBytes("Image.png"), "Wrong case must fail on Windows too.");
            alive = false;
            AssertThrows<ObjectDisposedException>(() => bounded.GetLength(), "Retained metadata references close with the Owner/Host guard.");
            AssertThrows<ObjectDisposedException>(() => bounded.ReadBytes(2), "Retained bounded readers close with the Owner/Host guard.");

        }

    }
}
