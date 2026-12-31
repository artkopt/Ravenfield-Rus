param(
    [string]$RavenfieldDir = 'D:\Games\SteamLibrary\steamapps\common\Ravenfield'
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$generated = Join-Path $repository 'artifacts\WorkshopBuild\UnityProject\Assets\RavenfieldRus\RavenfieldRus.txt'
if (-not (Test-Path -LiteralPath $generated)) {
    throw 'Build the Workshop version first.'
}
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $RavenfieldDir 'ravenfield_Data\Managed\Assembly-CSharp.dll'))
$scriptType = $assembly.GetType('MoonSharp.Interpreter.Script', $true)
$modules = $assembly.GetType('MoonSharp.Interpreter.CoreModules', $true)
$interpreter = [Activator]::CreateInstance($scriptType, [object[]]@([Enum]::Parse($modules, 'Ravenfield_Sandbox')))
$execute = $scriptType.GetMethod('DoString')

$source = Get-Content -Raw -LiteralPath $generated
$bootstrap = 'function behaviour(name) _G[name] = {} end' + [Environment]::NewLine + $source
$null = $execute.Invoke($interpreter, [object[]]@([string]$bootstrap, $null, 'RavenfieldRus'))
$tests = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'Localization.lua')
$result = $execute.Invoke($interpreter, [object[]]@([string]$tests, $null, 'Workshop test'))
Write-Host "MoonSharp assertions passed: $($result.Number)"
