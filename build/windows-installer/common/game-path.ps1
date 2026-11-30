# Shared game-session helpers. Definitions only; PowerShell 5.1 compatible.
function Test-DtmApiDolocTownGamePath {
    param(
        [Parameter(Mandatory = $true)] [string] $Path
    )

    try {
        if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
            return $false
        }

        $required = @(
            (Join-Path $Path 'DolocTown.exe'),
            (Join-Path $Path 'DolocTown_Data')
        )

        foreach ($item in $required) {
            if (-not (Test-Path -LiteralPath $item)) {
                return $false
            }
        }
    }
    catch {
        return $false
    }

    return $true
}

function Assert-DtmApiDolocTownGamePath {
    param(
        [Parameter(Mandatory = $true)] [string] $Path,
        [Parameter(Mandatory = $true)] [string] $Source
    )

    if (-not (Test-DtmApiDolocTownGamePath -Path $Path)) {
        throw "找不到游戏，请检查 $Source 的路径：$Path"
    }
}

function Resolve-DtmApiExplicitGamePath {
    param([string] $Path, [string] $Source)
    Assert-DtmApiDolocTownGamePath -Path $Path -Source $Source
    return (Resolve-Path -LiteralPath $Path).Path
}

function Resolve-DtmApiSteamLibraryGamePath {
    param([Parameter(Mandatory = $true)] [string] $LibraryRoot)

    try {
        $libraryRootFull = [System.IO.Path]::GetFullPath($LibraryRoot)
    }
    catch {
        return $null
    }
    $manifest = Join-Path $libraryRootFull 'steamapps\appmanifest_2285550.acf'
    if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) {
        return $null
    }

    $installDirectoryName = 'Doloc Town'
    try {
        $manifestText = Get-Content -Raw -LiteralPath $manifest
        $installDirMatch = [regex]::Match($manifestText, '"installdir"\s+"([^"]+)"', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if ($installDirMatch.Success -and -not [string]::IsNullOrWhiteSpace($installDirMatch.Groups[1].Value)) {
            $installDirectoryName = $installDirMatch.Groups[1].Value.Replace('\\', '\')
        }
    }
    catch {
        Write-Verbose "Could not read Steam appmanifest installdir from ${manifest}: $($_.Exception.Message)"
    }

    $candidate = Join-Path $libraryRootFull (Join-Path 'steamapps\common' $installDirectoryName)
    if (Test-DtmApiDolocTownGamePath -Path $candidate) {
        return (Resolve-Path -LiteralPath $candidate).Path
    }
    return $null
}

function Get-DtmApiWorkshopLibraryRoot {
    param([Parameter(Mandatory = $true)] [string] $RepoRoot)

    $repoRootFull = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\', '/')
    $match = [regex]::Match(
        $repoRootFull,
        '^(?<library>.+)[\\/]steamapps[\\/]workshop[\\/]content[\\/]2285550[\\/][^\\/]+[\\/]Content$',
        [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if (-not $match.Success) {
        return ''
    }
    return [System.IO.Path]::GetFullPath($match.Groups['library'].Value)
}

function Resolve-DolocTownGamePath {
    param(
        [string] $RepoRoot = (Get-RepoRoot),
        [switch] $AllowMissing
    )

    if ($env:DTMAPI_GAME_DIR) {
        return Resolve-DtmApiExplicitGamePath -Path $env:DTMAPI_GAME_DIR -Source 'DTMAPI_GAME_DIR'
    }

    $settings = Read-LocalSettings -RepoRoot $RepoRoot
    $settingsGameDir = if ($settings) { Get-DtmApiObjectProperty -Object $settings -Name 'GameDir' -Default '' } else { '' }
    if ($settingsGameDir) {
        return Resolve-DtmApiExplicitGamePath -Path ([string]$settingsGameDir) -Source 'local.settings.json GameDir'
    }

    $repoRootFull = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\', '/')
    foreach ($colocatedCandidate in @($repoRootFull, (Split-Path -Parent $repoRootFull))) {
        if (-not [string]::IsNullOrWhiteSpace($colocatedCandidate) -and
            (Test-DtmApiDolocTownGamePath -Path $colocatedCandidate)) {
            return (Resolve-Path -LiteralPath $colocatedCandidate).Path
        }
    }

    $workshopLibraryRoot = Get-DtmApiWorkshopLibraryRoot -RepoRoot $RepoRoot
    if (-not [string]::IsNullOrWhiteSpace($workshopLibraryRoot)) {
        $workshopLibraryGame = Resolve-DtmApiSteamLibraryGamePath -LibraryRoot $workshopLibraryRoot
        if (-not [string]::IsNullOrWhiteSpace($workshopLibraryGame)) {
            return $workshopLibraryGame
        }
    }

    if ($AllowMissing) {
        return $null
    }
    throw '找不到游戏，请设置 DTMAPI_GAME_DIR 或 local.settings.json 的 GameDir。'
}
