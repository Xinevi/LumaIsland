$ErrorActionPreference='Stop'
$k='HKCU:\Software\LumaIsland.SetupTest'
$un='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LumaIsland.SetupTest'
$root=Join-Path $env:LOCALAPPDATA 'Programs\LumaIsland.SetupTest'
function Invoke-TestSetup([string]$action,[int]$expected=0){
 $process=Start-Process -FilePath (Resolve-Path "$PSScriptRoot\..\out\Sandbox.exe") -ArgumentList $action -PassThru -WindowStyle Hidden -Wait
 if($process.ExitCode -ne $expected){throw "$action exit code $($process.ExitCode)"}
}
if((Test-Path $root) -or (Test-Path $un)){throw 'Setup test already present'}
Invoke-TestSetup '/quiet'
$first=Get-ItemPropertyValue $k Current
if((Get-Item "$k\Settings").ValueCount -ne 125 -or !(Test-Path "$root\$first\Island.exe")){throw 'clean'}
'clean install OK'
Set-ItemProperty "$k\Settings" 'Appearance.OffsetX' 13
Remove-ItemProperty "$k\Run" 'LumaIsland.SetupTest'
Invoke-TestSetup '/fail' 1
if((Get-ItemPropertyValue $k Current) -ne $first -or !(Test-Path "$root\$first\Island.exe")){throw 'rollback'}
'forced failure rollback OK'
Invoke-TestSetup '/quiet'
$second=Get-ItemPropertyValue $k Current
if($first -eq $second -or (Test-Path "$root\$first") -or !(Test-Path "$root\$second\Island.exe") -or (Get-ItemPropertyValue "$k\Settings" 'Appearance.OffsetX') -ne 13 -or (Get-Item "$k\Run").ValueCount){throw 'upgrade'}
'upgrade + preference + startup opt-out OK'
Invoke-TestSetup '/remove'
if((Test-Path $root) -or (Test-Path $un) -or (Get-ItemPropertyValue "$k\Settings" 'Appearance.OffsetX') -ne 13){throw 'uninstall'}
Set-ItemProperty "$k\Settings" 'Appearance.OffsetX' 0
'uninstall + settings retained OK'
