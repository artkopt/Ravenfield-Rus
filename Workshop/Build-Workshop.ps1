param(
    [string]$ToolsPackage,
    [string]$UnityEditor = 'C:\Program Files\Unity\Hub\Editor\2020.3.49f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($ToolsPackage)) {
    $ToolsPackage = Join-Path $repository 'artifacts\WorkshopBuild\RFTools.unitypackage'
    if (-not (Test-Path -LiteralPath $ToolsPackage)) {
        throw 'Specify -ToolsPackage with the official RFTools.unitypackage (https://ravenfieldgame.com/modding.html).'
    }
}
$package = (Resolve-Path -LiteralPath $ToolsPackage).Path
$editor = (Resolve-Path -LiteralPath $UnityEditor).Path
$buildRoot = Join-Path $repository 'artifacts\WorkshopBuild'
$unityProject = Join-Path $buildRoot 'UnityProject'
$unpacked = Join-Path $buildRoot 'RFTools'
$buildOutput = Join-Path $buildRoot 'Bundles'
$bundleRoot = Join-Path $repository 'artifacts\Workshop'
$assets = Join-Path $unityProject 'Assets\RavenfieldRus'
$log = Join-Path $buildRoot 'Unity.log'

foreach ($directory in $buildRoot, $unityProject, $unpacked, $buildOutput, $bundleRoot, $assets,
    (Join-Path $assets 'Editor'), (Join-Path $unityProject 'Packages'), (Join-Path $unityProject 'ProjectSettings')) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}

# These five components come directly from the official Unity package.
# The build workspace is ignored by Git; no third-party tool source is distributed.
$toolAssets = @{
    '7f8ca71ca01d2fb4098cb42abc5eceb7' = 'Assets/RFTools/Scripts/Ravenscript Tools/Components/ScriptedBehaviour.cs'
    'ec3b8824308adc64fb1901cef109132a' = 'Assets/RFTools/Scripts/Ravenscript Tools/MutatorContentMod.cs'
    'e6c285eb255fc14488a4e3a59f6990c9' = 'Assets/RFTools/Scripts/Ravenscript Tools/Components/Utils/MutatorEntry.cs'
    '8bc0a5d2936e67940a409f3637639c9d' = 'Assets/RFTools/Scripts/Ravenscript Tools/Components/Utils/MutatorConfiguration.cs'
    'fbb00d04af5fbe64f8dfab18cb9eaed0' = 'Assets/RFTools/Scripts/Ravenscript Tools/Components/Utils/MutatorConfigurationField.cs'
}
$members = foreach ($guid in $toolAssets.Keys) { "$guid/pathname"; "$guid/asset"; "$guid/asset.meta" }
& tar -xf $package -C $unpacked @members
if ($LASTEXITCODE -ne 0) { throw 'Cannot extract official Ravenfield tool assets.' }
foreach ($guid in $toolAssets.Keys) {
    $sourceDirectory = Join-Path $unpacked $guid
    $relative = (Get-Content -Raw -LiteralPath (Join-Path $sourceDirectory 'pathname')).Trim()
    if ($relative -cne $toolAssets[$guid]) { throw "Unexpected tool asset: $relative" }
    $destination = Join-Path $unityProject $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $sourceDirectory 'asset') -Destination $destination -Force
    Copy-Item -LiteralPath (Join-Path $sourceDirectory 'asset.meta') -Destination "$destination.meta" -Force
}

$utf8 = [System.Text.UTF8Encoding]::new($false)
[IO.File]::WriteAllText((Join-Path $unityProject 'ProjectSettings\ProjectVersion.txt'), ('m_EditorVersion: 2020.3.49f1' + [Environment]::NewLine), $utf8)
[IO.File]::WriteAllText((Join-Path $unityProject 'Packages\manifest.json'), '{"dependencies":{"com.unity.ugui":"1.0.0","com.unity.modules.assetbundle":"1.0.0","com.unity.modules.imageconversion":"1.0.0"}}', $utf8)

Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Editor\BuildWorkshop.cs') -Destination (Join-Path $assets 'Editor\BuildWorkshop.cs') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Fonts\NotoSans-Regular.ttf') -Destination (Join-Path $assets 'NotoSans-Regular.ttf') -Force
& dotnet build (Join-Path $repository 'Ravenfield-Rus.sln') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Dictionary compiler build failed.' }
$compiler = Join-Path $repository 'artifacts\BuildTools\Release\Ravenfield-Rus.Build.dll'
& dotnet $compiler $repository (Join-Path $assets 'RavenfieldRus.txt')
if ($LASTEXITCODE -ne 0) { throw 'RavenScript generation failed.' }

$env:RAVENFIELD_RUS_WORKSHOP_OUTPUT = $buildOutput
$start = @{
    FilePath = $editor
    ArgumentList = @('-batchmode', '-nographics', '-quit', '-projectPath', ('"' + $unityProject + '"'),
        '-executeMethod', 'RavenfieldRusWorkshopBuilder.Export', '-logFile', ('"' + $log + '"'))
    WindowStyle = 'Hidden'
    Wait = $true
    PassThru = $true
}
$process = Start-Process @start
if ($process.ExitCode -ne 0) {
    Get-Content -LiteralPath $log -Tail 80
    throw "Unity export failed with exit code $($process.ExitCode)."
}
$rfc = Join-Path $buildOutput 'ravenfield-rus.rfc'
if (-not (Test-Path -LiteralPath $rfc) -or -not (Select-String -LiteralPath $log -Pattern 'Ravenfield-Rus RFC verified:' -Quiet)) {
    throw 'The Unity build did not verify a new .rfc file.'
}
Copy-Item -LiteralPath $rfc -Destination (Join-Path $bundleRoot 'ravenfield-rus.rfc') -Force
Copy-Item -LiteralPath (Join-Path $assets 'RavenfieldRus-icon.png') -Destination (Join-Path $bundleRoot 'preview.png') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Fonts\OFL.txt') -Destination (Join-Path $bundleRoot 'OFL.txt') -Force
Get-Item -LiteralPath (Join-Path $bundleRoot 'ravenfield-rus.rfc')
