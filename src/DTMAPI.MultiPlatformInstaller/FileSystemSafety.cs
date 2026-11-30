using System;
using System.IO;

namespace DTMAPI.MultiPlatformInstaller;

internal static class FileSystemSafety
{
    public static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static void AssertNoLinksOnExistingPath(string root, string target)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        if (!path.Equals(root, PathComparison) && !path.StartsWith(root + Path.DirectorySeparatorChar, PathComparison))
            throw new InvalidDataException(path);
        while (true)
        {
            FileInfo entry = new(path);
            if (entry.LinkTarget != null || (entry.Attributes != (FileAttributes)(-1) && entry.Attributes.HasFlag(FileAttributes.ReparsePoint)))
                throw new IOException(InstallerText.LinkedPath(path));
            if (path.Equals(root, PathComparison)) return;
            path = Path.GetDirectoryName(path)!;
        }
    }
}
