param([string]$File)
$ErrorActionPreference='Stop'
# Windows PowerShell 5.1. This key stays in the maintainer's Windows user profile.
$params=[Security.Cryptography.CspParameters]::new(24)
$params.KeyContainerName='LumaIsland.Release.1'
$params.Flags=[Security.Cryptography.CspProviderFlags]::UseNonExportableKey
$key=[Security.Cryptography.RSACryptoServiceProvider]::new(3072,$params)
$key.PersistKeyInCsp=$true
$public=Join-Path $PSScriptRoot 'assets\release.pub'
if(!(Test-Path $public)){[IO.File]::WriteAllText($public,$key.ToXmlString($false))}
if([IO.File]::ReadAllText($public) -cne $key.ToXmlString($false)){throw 'This Windows user does not hold the signing key for this release channel.'}
if($File){
 $bytes=[IO.File]::ReadAllBytes((Resolve-Path $File))
 $signature=$key.SignData($bytes,'SHA256')
 if(!$key.VerifyData($bytes,'SHA256',$signature)){throw 'Verification failed'}
 [IO.File]::WriteAllBytes("$((Resolve-Path $File).Path).sig",$signature)
}
$key.Dispose()
