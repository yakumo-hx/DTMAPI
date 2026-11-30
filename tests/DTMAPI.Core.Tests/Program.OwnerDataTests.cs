using DTMAPI.Abstractions.Internal;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DTMAPI.Abstractions;
using DTMAPI.Core.Runtime;
using DTMAPI.Core.Services;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void OwnerDataRejectsBadPathsAndLinkedRoots()
        {
            string root = NewTempGameDir();
            var reader = new OwnerFileService(root, () => { });
            foreach (string key in new[] { "../escape", "/absolute", "C:/drive", "a//b", "a/./b", "a/../b", "CON.txt", "folder/NUL", "LPT1.json", "a.", "a ", "x:stream", "\\\\server\\share" })
                AssertThrows<ArgumentException>(() => reader.ReadText(key), "Invalid portable relative key must be rejected: " + key);
            File.WriteAllText(Path.Combine(root, "Case.txt"), "case");
            AssertThrows<ArgumentException>(() => reader.ReadText("case.txt"), "A mismatched case must be rejected consistently across filesystems.");
            string outside = NewTempGameDir();
            File.WriteAllText(Path.Combine(outside, "secret.txt"), "outside");
            string link = Path.Combine(root, "linked");
            Directory.CreateSymbolicLink(link, outside);
            try
            {
                AssertThrows<ArgumentException>(() => reader.ReadText("linked/secret.txt"), "Linked child path must not escape its package.");
                AssertThrows<ArgumentException>(() => new OwnerFileService(link, () => { }).ReadText("secret.txt"), "Linked package root must also be rejected.");
            }
            finally { Directory.Delete(link); }
            File.WriteAllBytes(Path.Combine(root, "bad.txt"), new byte[] { 0xff, 0xff });
            Assert(reader.ReadText("bad.txt").Status == PackageFileStatus.Corrupt, "Invalid UTF-8 cannot be silently replaced.");
            using (var held = new FileStream(Path.Combine(root, "Case.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert(reader.ReadText("Case.txt").Status == PackageFileStatus.IoError, "A locked package file is an IO failure, not Missing.");
        }

        private static void OwnerDataAllowsLinkedParents()
        {
            string physicalRoot = NewTempGameDir();
            string linkedParent = Path.Combine(NewTempGameDir(), "mapped-drive");
            Directory.CreateSymbolicLink(linkedParent, physicalRoot);
            try
            {
                string package = Path.Combine(linkedParent, "workshop", "package");
                Directory.CreateDirectory(Path.Combine(package, "data"));
                File.WriteAllText(Path.Combine(package, "data", "settings.json"), "package data");
                File.WriteAllBytes(Path.Combine(package, "data", "image.bin"), new byte[] { 1, 2, 3 });
                var reader = new OwnerFileService(package, () => { });
                var resources = new ModResourceService(package, () => { });
                Assert(reader.ReadText("data/settings.json").Value == "package data", "Package text remains readable below a linked installation parent.");
                Assert(resources.ReadBytes("data/image.bin").Value!.SequenceEqual(new byte[] { 1, 2, 3 }), "Package resources remain readable below a linked installation parent.");
                Assert(reader.ReadText("PackData/content.json").Status == PackageFileStatus.Missing, "An absent optional file below a linked parent remains Missing.");
            }
            finally { Directory.Delete(linkedParent); }
        }


    }
}
