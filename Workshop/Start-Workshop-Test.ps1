param(
    [string]$RavenfieldDir = 'D:\Games\SteamLibrary\steamapps\common\Ravenfield',
    [switch]$DirectMatch
)

$ErrorActionPreference = 'Stop'
if (Get-Process ravenfield -ErrorAction SilentlyContinue) {
    throw 'Close Ravenfield before starting the Workshop test.'
}

$game = (Resolve-Path -LiteralPath $RavenfieldDir).Path
$executable = Join-Path $game 'ravenfield.exe'
$bundle = Join-Path $PSScriptRoot '..\artifacts\Workshop\ravenfield-rus.rfc'
if (-not (Test-Path -LiteralPath $bundle)) {
    throw 'Build the Workshop version first.'
}
$bundle = (Resolve-Path -LiteralPath $bundle).Path
$config = Join-Path $game 'doorstop_config.ini'
if ((Test-Path -LiteralPath $config) -and
    (Select-String -LiteralPath $config -Pattern '^\s*ignore_disable_switch\s*=\s*true\s*$' -Quiet)) {
    throw 'Doorstop ignores its disable environment variable. Disable Doorstop manually for this test.'
}

# Disable the external loader for this launch only. The existing game installation
# and its configuration are not changed.
$previous = [Environment]::GetEnvironmentVariable('DOORSTOP_DISABLE', 'Process')
try {
    [Environment]::SetEnvironmentVariable('DOORSTOP_DISABLE', 'TRUE', 'Process')
    $arguments = @('-nointro', '--doorstop-enabled', 'false')
    if ($DirectMatch) {
        $arguments += @('-nocontentmods', ('"-testcontentmod ' + $bundle + '"'), '"-map Vehicle Testing"')
    }
    Start-Process -FilePath $executable -WorkingDirectory $game -ArgumentList $arguments | Out-Null
}
finally {
    [Environment]::SetEnvironmentVariable('DOORSTOP_DISABLE', $previous, 'Process')
}
