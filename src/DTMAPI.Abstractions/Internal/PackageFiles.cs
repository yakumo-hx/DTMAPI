namespace DTMAPI.Abstractions.Internal
{
    internal enum PackageFileStatus { Found, Missing, Corrupt, AccessDenied, IoError }

    internal sealed class PackageFileResult<T>
    {
        internal PackageFileResult(PackageFileStatus status, T? value, string message = "")
        {
            Status = status;
            Value = value;
            Message = message;
        }

        internal PackageFileStatus Status { get; }
        internal T? Value { get; }
        internal string Message { get; }
    }

    internal interface IPackageTextReader
    {
        PackageFileResult<string> ReadText(string key);
    }

    internal interface IPackageResourceReader
    {
        PackageFileResult<byte[]> ReadBytes(string key);
    }
}
