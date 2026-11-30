[CmdletBinding()]
param([string]$OutputRoot='', [string]$Configuration='Release')
. "$PSScriptRoot/windows-installer/common.ps1"
$apiRepo=Get-RepoRoot
$apiDotnet=Get-DotNetExe -RepoRoot $apiRepo
if(-not $OutputRoot){$OutputRoot=Join-Path $apiRepo '.tools/api-references'}
$OutputRoot=[IO.Path]::GetFullPath($OutputRoot)
[void][IO.Directory]::CreateDirectory($OutputRoot)
$apiProject=Join-Path $apiRepo 'src/DTMAPI.Abstractions/DTMAPI.Abstractions.csproj'
& $apiDotnet build $apiProject -c $Configuration --nologo -m:1 -p:GenerateDocumentationFile=true -p:NoWarn=1591
if($LASTEXITCODE){throw 'API reference build failed: DTMAPI.Abstractions'}
foreach($extension in @('dll','xml')){
    $apiFile=Join-Path (Split-Path $apiProject) "bin/$Configuration/netstandard2.0/DTMAPI.Abstractions.$extension"
    Copy-Item -LiteralPath $apiFile -Destination $OutputRoot -Force
}
Write-Output "API DLL/XML references: $OutputRoot"
