# Windows PowerShell 5.1. Read-only check of the published artifacts.
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\..\out"
$asm=[Reflection.Assembly]::LoadFile((Resolve-Path app\IslandAssist.exe).Path)
$t=$asm.GetType('IslandAssist')
$flags=[Reflection.BindingFlags]'Static,NonPublic'
function Get-ReleaseObject([string]$kind,[string]$endpoint){
 $type=$t.GetNestedType($kind)
 $t.GetMethod('Metadata',$flags).MakeGenericMethod($type).Invoke($null,@($endpoint))
}
$project=Get-ReleaseObject 'Project' ''
if($project.id -ne 1503652073 -or $project.full_name -cne 'Xinevi/LumaIsland'){throw 'Unexpected project'}
$r=Get-ReleaseObject 'Release' '/releases/latest'
if($r.tag_name -cne 'v1.0.2' -or $r.draft -or $r.prerelease){throw 'Unexpected version'}
$file='LumaIsland-Setup.exe'
$fetch=$t.GetMethod('Fetch',$flags)
$content=$fetch.Invoke($null,@($r,$file,67108864))
$sig=$fetch.Invoke($null,@($r,($file+'.sig'),4096))
$check=$t.GetMethod('Signed',$flags)
if(!$check.Invoke($null,@($content,$sig))){throw 'Signature mismatch'}
if(![Linq.Enumerable]::SequenceEqual([byte[]]$content,[IO.File]::ReadAllBytes((Resolve-Path $file)))){throw 'Local mismatch'}
$content[0]=$content[0] -bxor 1
if($check.Invoke($null,@($content,$sig))){throw 'Corruption was not detected'}
'PASS GitHub identity, release, asset URL, SHA256, RSA signature, file comparison and negative test'
