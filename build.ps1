param([string]$Compiler='C:\Program Files\Windhawk\Compiler',[string]$Sdk,[switch]$SkipNative,[switch]$TestSetup)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
$n="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$stage="$PSScriptRoot\out\app"
New-Item -ItemType Directory -Force $stage | Out-Null
. "$PSScriptRoot\icon.ps1"
New-IslandIcon "$PSScriptRoot\out\island.ico"
function Assert-Build { if($LASTEXITCODE){throw "Build failed with exit code $LASTEXITCODE"} }
if(!$SkipNative){
 $rc=Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\rc.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
 if(!$rc){throw 'Windows SDK x64 resource compiler (rc.exe) required'}
 @('1 ICON "island.ico"','101 RCDATA "../assets/spotify.png"','102 RCDATA "../assets/yandex-music.png"') | Set-Content out/island.rc -Encoding ascii
 Push-Location out
 try{ & $rc.FullName /nologo /fo island.res island.rc; Assert-Build }finally{ Pop-Location }
 & "$Compiler\bin\clang++.exe" -std=c++23 -O2 -s -static -target x86_64-w64-mingw32 -municode -mwindows -DUNICODE -D_UNICODE -DWINVER=0x0A00 -D_WIN32_WINNT=0x0A00 -D_WIN32_IE=0x0A00 -DNTDDI_VERSION=0x0A000008 -D__USE_MINGW_ANSI_STDIO=0 -Wno-pragma-pack -Wno-pragma-system-header-outside-header src\Island.cpp out\island.res -lole32 -loleaut32 -lshcore -ld2d1 -ldwrite -ldwmapi -lgdi32 -luser32 -lshell32 -lruntimeobject -lwindowscodecs -lsetupapi -lwinhttp -lpdh -lwinmm -lcrypt32 -lws2_32 -liphlpapi -lversion -DWIN32_LEAN_AND_MEAN -luuid -o "$stage\Island.exe"
 Assert-Build
}
if(!$Sdk){
 $Sdk="$PSScriptRoot\out\sdk"
 $ver='1.0.4370.26'
 $zip="$PSScriptRoot\out\sdk.zip"
 if(!(Test-Path $zip)){Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$ver/microsoft.web.webview2.$ver.nupkg" -OutFile $zip -UseBasicParsing}
 if((Get-FileHash $zip).Hash -ne '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'){throw 'Invalid SDK digest'}
 Expand-Archive -Path $zip -DestinationPath $Sdk -Force
}
$core='Microsoft.Web.WebView2.Core.dll'
$wf='Microsoft.Web.WebView2.WinForms.dll'
Copy-Item "$Sdk\lib\net462\$core","$Sdk\lib\net462\$wf","$Sdk\runtimes\win-x64\native\WebView2Loader.dll","$Sdk\NOTICE.txt","$Sdk\LICENSE.txt","LICENSE","assets/Unbounded.ttf","assets/Unbounded-OFL.txt" $stage
$flags=@('/nologo','/win32icon:out\island.ico','/codepage:65001','/optimize+','/platform:x64','/target:winexe','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll')
& "$n\csc.exe" @flags /out:"$stage\IslandAssist.exe" /r:"$n\WPF\UIAutomationClient.dll" /r:"$n\WPF\UIAutomationTypes.dll" /r:"$n\WPF\WindowsBase.dll" /r:Accessibility.dll /r:System.Security.dll /r:System.Management.dll /r:Microsoft.CSharp.dll /resource:assets\release.pub,release.pub src\IslandAssist.cs src\Desktop.cs src\Tray.cs src\Labels.cs src\Update.cs src\Layout.cs src\IslandDialog.cs
Assert-Build
& "$n\csc.exe" @flags /out:"$stage\IslandMeter.exe" /r:"$stage\$core" /r:"$stage\$wf" src\Meter.cs
Assert-Build
if(!(Test-Path src\Setup.cs)){throw 'Missing setup'}
$files=@('Island.exe','IslandAssist.exe','IslandMeter.exe',$core,$wf,'WebView2Loader.dll','LICENSE','LICENSE.txt','NOTICE.txt','Unbounded.ttf','Unbounded-OFL.txt')|ForEach-Object {Join-Path $stage $_}
Compress-Archive -LiteralPath $files -DestinationPath out/payload.zip -Force
$setup='out\LumaIsland-Setup.exe'
if($TestSetup){$flags+='/define:SANDBOX';$setup='out\Sandbox.exe'}
& "$n\csc.exe" @flags /r:Microsoft.CSharp.dll /out:$setup /r:System.IO.Compression.dll /resource:out\payload.zip,payload /resource:assets\defaults.json,defaults src\Setup.cs src\IslandDialog.cs
Assert-Build
Get-FileHash $setup
} finally { Pop-Location }
