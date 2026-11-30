param(
    [string] $ProductsPath = '',
    [string] $ProductSourceRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:DtmApiProductsPath = $ProductsPath
$script:DtmApiProductSourceRoot = if ($ProductSourceRoot) { [IO.Path]::GetFullPath($ProductSourceRoot) } else { [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')) }

function Import-DtmApiRuntimeVersionAuthority {
    $candidates = @(
        (Join-Path $PSScriptRoot 'dtmapi-runtime-version.props'),
        (Join-Path (Split-Path -Parent $PSScriptRoot) 'dtmapi-runtime-version.props')
    )
    $path = @($candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1)
    if ($path.Count -ne 1) {
        throw "Missing DTMAPI Runtime version authority. Expected dtmapi-runtime-version.props beside release-common.ps1 or under build."
    }

    [xml] $document = Get-Content -Raw -Encoding UTF8 -LiteralPath $path[0]
    $schemaNode = $document.SelectSingleNode('/Project/PropertyGroup/DtmApiVersionAuthoritySchema')
    $releaseNode = $document.SelectSingleNode('/Project/PropertyGroup/DtmApiReleaseVersion')
    $binaryNode = $document.SelectSingleNode('/Project/PropertyGroup/DtmApiBinaryFileVersion')
    $assemblyNode = $document.SelectSingleNode('/Project/PropertyGroup/DtmApiAssemblyCompatibilityVersion')
    if ($null -eq $schemaNode -or [string]$schemaNode.InnerText -ne '1') {
        throw "Unsupported DTMAPI Runtime version authority schema in $($path[0])."
    }
    if ($null -eq $releaseNode -or [string]::IsNullOrWhiteSpace([string]$releaseNode.InnerText)) {
        throw "DTMAPI Runtime version authority has no release version: $($path[0])"
    }
    if ($null -eq $binaryNode -or [string]$binaryNode.InnerText -notmatch '^\d+\.\d+\.\d+\.\d+$') {
        throw "DTMAPI Runtime version authority has an invalid numeric binary version: $($path[0])"
    }
    if ($null -eq $assemblyNode -or [string]$assemblyNode.InnerText -notmatch '^\d+\.\d+\.\d+\.\d+$') {
        throw "DTMAPI Runtime version authority has an invalid assembly compatibility version: $($path[0])"
    }

    return [pscustomobject]@{
        Path = [System.IO.Path]::GetFullPath([string]$path[0])
        ReleaseVersion = [string]$releaseNode.InnerText
        BinaryFileVersion = [string]$binaryNode.InnerText
        AssemblyCompatibilityVersion = [string]$assemblyNode.InnerText
    }
}

$script:DtmApiVersionAuthority = Import-DtmApiRuntimeVersionAuthority
$script:DtmApiReleaseVersion = $script:DtmApiVersionAuthority.ReleaseVersion
$script:DtmApiBinaryVersion = $script:DtmApiVersionAuthority.BinaryFileVersion
$script:DtmApiAssemblyCompatibilityVersion = $script:DtmApiVersionAuthority.AssemblyCompatibilityVersion

function Write-Utf8NoBomJson {
    param(
        [Parameter(Mandatory = $true)] [string] $Path,
        [Parameter(Mandatory = $true)] $Value,
        [int] $Depth = 12
    )

    $parent = Split-Path -Parent $Path
    if ($parent) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }

    $json = $Value | ConvertTo-Json -Depth $Depth
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $json, $utf8NoBom)
}

function Remove-DtmApiWorkshopDownloadMarkers {
    param(
        [Parameter(Mandatory = $true)] [string] $PackageRoot
    )

    $resolvedRoot = [System.IO.Path]::GetFullPath($PackageRoot)
    if (-not (Test-Path -LiteralPath $resolvedRoot -PathType Container)) {
        throw "Workshop package root is missing: $resolvedRoot"
    }

    $getItemCommand = Get-Command Get-Item -ErrorAction Stop
    $removeItemCommand = Get-Command Remove-Item -ErrorAction Stop
    if (-not $getItemCommand.Parameters.ContainsKey('Stream') -or
        -not $removeItemCommand.Parameters.ContainsKey('Stream')) {
        throw 'The current PowerShell file-system provider cannot verify or remove alternate data streams from a Workshop package.'
    }

    $downloadMarkers = New-Object 'System.Collections.Generic.List[object]'
    foreach ($file in @(Get-ChildItem -LiteralPath $resolvedRoot -Recurse -Force -File)) {
        $alternateStreams = @(Get-Item -LiteralPath $file.FullName -Stream * -ErrorAction Stop |
            Where-Object { [string]$_.Stream -cne ':$DATA' })
        foreach ($stream in $alternateStreams) {
            $streamName = [string]$stream.Stream
            if (-not [string]::Equals($streamName, 'Zone.Identifier', [System.StringComparison]::Ordinal)) {
                throw "Workshop package contains an unexpected alternate data stream: $($file.FullName):$streamName"
            }

            $downloadMarkers.Add([pscustomobject]@{
                Path = $file.FullName
                Stream = $streamName
            }) | Out-Null
        }
    }

    foreach ($marker in @($downloadMarkers.ToArray())) {
        Remove-Item -LiteralPath $marker.Path -Stream $marker.Stream -Force -ErrorAction Stop
    }

    foreach ($file in @(Get-ChildItem -LiteralPath $resolvedRoot -Recurse -Force -File)) {
        $remaining = @(Get-Item -LiteralPath $file.FullName -Stream * -ErrorAction Stop |
            Where-Object { [string]$_.Stream -cne ':$DATA' })
        if ($remaining.Count -gt 0) {
            throw "Workshop package retained an alternate data stream after normalization: $($file.FullName):$($remaining[0].Stream)"
        }
    }
}

function Get-DtmApiSourceCommit {
    param(
        [string] $RepoRoot
    )

    $git = Get-Command git -ErrorAction SilentlyContinue
    if (-not $RepoRoot -or -not $git) {
        return ''
    }

    try { $commit = & $git.Source -C $RepoRoot rev-parse --short=12 HEAD 2>$null }
    catch { return '' }
    if ($LASTEXITCODE -ne 0) {
        return ''
    }

    return ($commit | Select-Object -First 1)
}

function Get-DtmApiPersistentRoot {
    if ($env:DTMAPI_DOLOC_PERSISTENT_ROOT) {
        return [System.IO.Path]::GetFullPath($env:DTMAPI_DOLOC_PERSISTENT_ROOT)
    }

    return Join-Path ([Environment]::GetFolderPath('UserProfile')) 'AppData\LocalLow\RedSawGames\DolocTown'
}

function Get-DtmApiReleaseProducts {
    if (-not $script:DtmApiProductsPath) {
        throw 'Pass -ProductsPath to the release list.'
    }
    $products = Get-Content -Raw -Encoding UTF8 -LiteralPath $script:DtmApiProductsPath | ConvertFrom-Json
    return $products
}

function Get-DtmApiProductDefinitions {
    foreach ($product in @(Get-DtmApiReleaseProducts)) {
        $sourceRoot = Join-Path $script:DtmApiProductSourceRoot $product.sourceRoot
        $manifestPath = Join-Path $sourceRoot 'manifest.json'
        # Runtime packages have their own builders and no Mod manifest.
        if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { continue }
        $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath | ConvertFrom-Json
        $info = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $sourceRoot 'info.json') | ConvertFrom-Json
        $project = Get-ChildItem -LiteralPath $sourceRoot -Filter '*.csproj' -File | Select-Object -First 1
        $entryDll = [string](Get-DtmApiMapValue $manifest 'EntryDll' '')
        $packageDll = [IO.Path]::GetFileName($entryDll.Replace('\', '/'))
        $sourceDll = $packageDll
        if ($project) {
            [xml]$projectXml = Get-Content -Raw -Encoding UTF8 -LiteralPath $project.FullName
            $assemblyName = $projectXml.SelectSingleNode('/Project/PropertyGroup/AssemblyName')
            $sourceDll = $(if ($assemblyName) { $assemblyName.InnerText } else { $project.BaseName }) + '.dll'
        }
        [ordered]@{
            SourceRoot = [string]$product.sourceRoot
            WorkshopId = [string]$product.workshopId
            OfficialFolder = [string]$product.uploadFolder
            PackageName = [string]$product.uploadFolder
            UniqueID = [string]$manifest.UniqueID
            DisplayName = [string]$info.name
            Project = $(if ($project) { $project.BaseName } else { '' })
            SourceDll = $sourceDll
            PackageDll = $packageDll
            ContentOnly = [string]$manifest.Type -eq 'ContentPack'
        }
    }
}

function Test-DtmApiMapKey {
    param(
        [Parameter(Mandatory = $true)] $Map,
        [Parameter(Mandatory = $true)] [string] $Key
    )

    if ($Map -is [System.Collections.IDictionary]) {
        return $Map.Contains($Key)
    }

    return $null -ne $Map.PSObject.Properties[$Key]
}

function Get-DtmApiMapValue {
    param(
        [Parameter(Mandatory = $true)] $Map,
        [Parameter(Mandatory = $true)] [string] $Key,
        $Default = $null
    )

    if ($Map -is [System.Collections.IDictionary]) {
        if ($Map.Contains($Key)) {
            return $Map[$Key]
        }

        return $Default
    }

    $property = $Map.PSObject.Properties[$Key]
    if ($property) {
        return $property.Value
    }

    return $Default
}
