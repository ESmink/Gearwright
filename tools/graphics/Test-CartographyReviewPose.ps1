param(
    [Parameter(Mandatory = $true)][string]$Model,
    [string]$OutputDirectory = 'generated/cartography-astra-review/sdk-checks',
    [string]$PythonPath = '',
    [switch]$RuntimeRig
)

. (Join-Path $PSScriptRoot 'Graphics.Common.ps1')

$root = Get-GraphicsProjectRoot
$python = Resolve-GearwrightPython -PythonPath $PythonPath
$modelPath = (Resolve-Path -LiteralPath $Model).Path
$shape = Get-Content -LiteralPath $modelPath -Raw | ConvertFrom-Json
$env:PYTHONPATH = Join-Path $root 'tools/graphics'
$invariant = [Globalization.CultureInfo]::InvariantCulture
$targets = @(
    @{ Name = 'centre'; U = '.5'; V = '.5' },
    @{ Name = 'upper-left'; U = '0'; V = '1' },
    @{ Name = 'upper-right'; U = '1'; V = '1' },
    @{ Name = 'lower-left'; U = '0'; V = '0' },
    @{ Name = 'lower-right'; U = '1'; V = '0' },
    @{ Name = 'upper-centre'; U = '.5'; V = '1' }
)

# Run Test-Project.ps1 -RequireBuild first to prepare the native SDK contract runner.
foreach ($target in $targets) {
    $code = 'stamp-' + $target.Name
    $animations = @($shape.animations | Where-Object { $_.code -eq $code })
    if ($animations.Count -ne 1) { throw "Expected one animation for $code." }
    $animation = $animations[0]
    $seated = @($animation.keyframes | Where-Object {
        [Math]::Abs($_.elements.'lift-platform'.offsetZ - .6) -lt .000001
    })
    $moving = @($animation.keyframes | Where-Object {
        $_.elements.'z-fixed-output'.rotationZ -gt 1 -and $_.elements.'z-fixed-output'.rotationZ -lt 89
    })
    if ($seated.Count -eq 0 -or $moving.Count -lt 3) { throw "Missing seated or moving stamp poses in $code." }
    $contactFrame = [double]$seated[[int][Math]::Floor($seated.Count / 2)].frame
    $lowerFrame = [double]$moving[[int][Math]::Floor($moving.Count / 3)].frame + .5
    $liftFrame = [double]$moving[[int][Math]::Floor(2 * $moving.Count / 3)].frame + .5
    $frames = (@(0, 35.5, $lowerFrame, $contactFrame, $liftFrame,
        ($animation.quantityframes - 17.5), ($animation.quantityframes - 1)) |
        Select-Object -Unique | ForEach-Object { ([double]$_).ToString($invariant) }) -join ','
    $output = Join-Path $OutputDirectory ($target.Name + '.json')
    $probeArguments = @(
        (Join-Path $root 'tools/graphics/prepare_pose_probe.py'),
        '--model', $modelPath, '--animation', $code, '--frames', $frames, '--output', $output,
        '--contact-element', 'stamp-sole', '--contact-frame', $contactFrame.ToString($invariant),
        '--target-u', $target.U, '--target-v', $target.V
    )
    & $python @probeArguments
    if ($LASTEXITCODE -ne 0) { throw "CPU pose export failed for $code." }
    $probeMode = if ($RuntimeRig) { '--cartography-rig-probe' } else { '--model-pose-probe' }
    & dotnet run --no-build --project (Join-Path $root 'tests/Gearwright.Contracts/Gearwright.Contracts.csproj') `
        -c Release -- $probeMode $output
    if ($LASTEXITCODE -ne 0) { throw "Native pose or map contact comparison failed for $code." }
}

Write-Host 'All six cartography map targets and their sampled native poses passed.' -ForegroundColor Green
