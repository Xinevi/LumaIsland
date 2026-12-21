param([string]$Locale='en-US',[string]$Path='repo/out/app/IslandAssist.exe')
$ErrorActionPreference='Stop'
[Threading.Thread]::CurrentThread.CurrentUICulture=[Globalization.CultureInfo]::GetCultureInfo($Locale)
$t=[Reflection.Assembly]::LoadFile((Resolve-Path $Path).Path).GetType("IslandAssist")
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$lang=$t.GetMethod('Tr',$flags).Invoke($null,@('RU','EN'))
if($lang -ne $Locale.Substring(0,2)){throw $lang}
$dummy=[guid]::NewGuid().ToString('N')
$protected=$t.GetMethod('ProtectApi',$flags).Invoke($null,@($dummy))
Add-Type -AssemblyName System.Security
if([Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect($protected,$null,'CurrentUser')) -ne $dummy){throw 'DPAPI'}
$ask=$t.GetMethod('AskLayout',$flags)
$params=[object[]]::new(3);$params[0]='[]';$params[1]='';$params[2]=[string[]]@('1','2')
if($ask.Invoke($null,$params) -ne -1){throw 'unexpected network'}
"PASS $Locale, DPAPI and missing key"
