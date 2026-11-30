# Shared repository helpers. Definitions only; PowerShell 5.1 compatible.
function Get-RepoRoot {
    $scriptDir = Split-Path -Parent $PSCommandPath
    return (Resolve-Path -LiteralPath (Join-Path $scriptDir '../../..')).Path
}

function Get-DtmApiObjectProperty {
    param(
        $Object,
        [Parameter(Mandatory = $true)] [string] $Name,
        $Default = $null
    )

    if ($null -ne $Object -and $Object.PSObject.Properties[$Name]) {
        return $Object.$Name
    }
    return $Default
}

function Invoke-DtmApiGitValue {
    param(
        [string] $RepoRoot = (Get-RepoRoot),
        [Parameter(Mandatory = $true)] [string[]] $Arguments
    )

    $git = Get-Command git -ErrorAction SilentlyContinue
    if (-not $git) {
        return ''
    }

    $output = & $git.Source -C $RepoRoot @Arguments 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $output) {
        return ''
    }

    return [string]($output | Select-Object -First 1)
}

function Read-LocalSettings {
    param(
        [string] $RepoRoot = (Get-RepoRoot)
    )

    $path = Join-Path $RepoRoot 'local.settings.json'
    if (-not (Test-Path -LiteralPath $path) -and (Test-Path -LiteralPath (Join-Path $RepoRoot '../local.settings.json'))) {
        $path = Join-Path $RepoRoot '../local.settings.json'
    }
    if (Test-Path $path) {
        return Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
    }
    return $null
}

function Get-DtmapiOutputDir {
    param(
        [string] $RepoRoot = (Get-RepoRoot),
        [string] $Configuration = 'Release'
    )
    return Join-Path $RepoRoot "src\DTMAPI.BepInExBootstrap\bin\$Configuration\netstandard2.0"
}
