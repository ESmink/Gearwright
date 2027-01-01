param([switch]$Verify, [string]$VintageStoryPath = '')

$ErrorActionPreference = 'Stop'
if ($Verify) {
    $soundArgs = @('--verify')
} else {
    . (Join-Path $PSScriptRoot '../Common.ps1')
    $soundGamePath = Find-VintageStoryInstall -RequestedPath $VintageStoryPath
    if (-not $soundGamePath) { throw 'Installed Vintage Story recordings are required to build the machine audio.' }
    $soundArgs = @('--build', '--game-assets', (Join-Path $soundGamePath 'assets'))
}
foreach ($family in 'machine', 'cartography', 'worldspike') {
    & python (Join-Path $PSScriptRoot ($family + '_sound_assets.py')) @soundArgs
    if ($LASTEXITCODE -ne 0) { throw "Sound generation or verification failed for $family." }
}
[string[]]$bellArgs = @()
if (-not $Verify) { $bellArgs = @('--build') }
& python (Join-Path $PSScriptRoot 'flywheel_bell.py') @bellArgs
if ($LASTEXITCODE -ne 0) { throw 'Flywheel bell generation or verification failed.' }
