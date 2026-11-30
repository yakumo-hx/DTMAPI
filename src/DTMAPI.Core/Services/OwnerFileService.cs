using DTMAPI.Abstractions.Internal;
using System;
using System.IO;
using System.Text;
using DTMAPI.Abstractions;

namespace DTMAPI.Core.Services
{
    internal sealed class OwnerFileService : IPackageTextReader
    {
        private readonly string packageRoot;
        private readonly Action ensureActive;
        internal OwnerFileService(string packageRoot, Action ensureActive)
        { this.packageRoot = packageRoot; this.ensureActive = ensureActive; }

        public PackageFileResult<string> ReadText(string key)
        {
            ensureActive();
            key = OwnerFilePath.NormalizeKey(key);
            try
            {
                string path = OwnerFilePath.Resolve(packageRoot, key);
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), false))
                        return new PackageFileResult<string>(PackageFileStatus.Found, reader.ReadToEnd());
                }
            }
            catch (FileNotFoundException) { return new PackageFileResult<string>(PackageFileStatus.Missing, null); }
            catch (DirectoryNotFoundException) { return new PackageFileResult<string>(PackageFileStatus.Missing, null); }
            catch (UnauthorizedAccessException) { return new PackageFileResult<string>(PackageFileStatus.AccessDenied, null, message: "Package file access denied."); }
            catch (DecoderFallbackException) { return new PackageFileResult<string>(PackageFileStatus.Corrupt, null, message: "Package text is not valid UTF-8."); }
            catch (IOException) { return new PackageFileResult<string>(PackageFileStatus.IoError, null, message: "Package file could not be read."); }
        }
    }
}
