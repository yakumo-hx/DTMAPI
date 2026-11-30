param(
    [Parameter(Mandatory)][string] $PackageRoot,
    [string] $Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/windows-installer/common.ps1"
$repo = Get-RepoRoot
$dotnet = Get-DotNetExe -RepoRoot $repo
Import-DtmApiRuntimePackageFiles
$project = Join-Path $repo 'src/DTMAPI.MultiPlatformInstaller/DTMAPI.MultiPlatformInstaller.csproj'
foreach ($rid in @('win-x64','linux-x64')) {
    $output = Join-Path $repo "src/DTMAPI.MultiPlatformInstaller/bin/$Configuration/net8.0/$rid/publish"
    & $dotnet publish $project -c $Configuration -r $rid --self-contained true -o $output
    if ($LASTEXITCODE -ne 0) { throw "Installer publish failed: $rid" }
    if ($rid -eq 'win-x64') {
        $source = Join-Path $output 'DTMAPI-Installer.exe'
        $target = Join-Path $PackageRoot ([DTMAPI.MultiPlatformInstaller.RuntimePackageFiles]::WindowsHost)
    } else {
        $source = Join-Path $output 'DTMAPI-Installer'
        $target = Join-Path $PackageRoot ([DTMAPI.MultiPlatformInstaller.RuntimePackageFiles]::LinuxHost)
    }
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath $source -Destination $target -Force
}
