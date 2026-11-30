namespace DTMAPI.Authoring.Contracts;

public static class AuthorSdkContract
{
    public const string SdkVersion = "0.7.5";
    // Tool defaults describe the current format; Runtime performs its own version check.
    public const string TargetRuntimeVersion = "0.7.5";
    public const string PackageManifestPath = "Content/DTMAPI/manifest.json";
}

public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error
}

public sealed class AuthorDiagnostic
{
    public string Code { get; set; } = string.Empty;
    public DiagnosticSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Guidance { get; set; } = string.Empty;
}

public sealed class CommandReport
{
    public string Command { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string SdkVersion { get; set; } = AuthorSdkContract.SdkVersion;
    public string TargetRuntimeVersion { get; set; } = AuthorSdkContract.TargetRuntimeVersion;
    public string RootPath { get; set; } = string.Empty;
    public string OutputPath { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public List<AuthorDiagnostic> Diagnostics { get; set; } = new();
    public SortedDictionary<string, string> Values { get; set; } = new(StringComparer.Ordinal);
}

public sealed class RuntimeManifest
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeContractVersion { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? DependencyContractVersion { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string UniqueID { get; set; } = string.Empty;
    public string EntryDll { get; set; } = string.Empty;
    public string EntryType { get; set; } = string.Empty;
    public string MinimumDTMApiVersion { get; set; } = string.Empty;
    public string MinimumGameVersion { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string CodeModKind { get; set; } = string.Empty;
    public List<RuntimeManifestDependency> Dependencies { get; set; } = new();
    public List<string> UpdateKeys { get; set; } = new();
}

public sealed class RuntimeManifestDependency
{
    public string UniqueID { get; set; } = string.Empty;
    public string MinimumVersion { get; set; } = string.Empty;
    public bool Required { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DependencyVersionRange? VersionRange { get; set; }
}

public sealed class DependencyVersionRange
{
    [System.Text.Json.Serialization.JsonPropertyName("minimumInclusive")]
    public string MinimumInclusive { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonPropertyName("maximumExclusive")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? MaximumExclusive { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("includePrerelease")]
    public bool IncludePrerelease { get; set; }
}
