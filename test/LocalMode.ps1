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
$params=[object[]]::new(2);$params[0]='[]';$params[1]=''
if($ask.Invoke($null,$params) -ne -1){throw 'unexpected network'}
"PASS $Locale, DPAPI and missing key"
Add-Type -AssemblyName System.Drawing
$a=[Drawing.Rectangle]::new(-1280,-55,1280,976)
$o=[Drawing.Rectangle]::new(-800,-43,320,44)
$win=[Drawing.Rectangle]::new(-740,-35,370,600)
$clip=$t.GetMethod("CropRegion",$flags).Invoke($null,@($a,$win,$o,$o))
if(!$a.Contains($clip) -or !$win.Contains($clip) -or $clip.Width -gt 640 -or $clip.Height -gt 240){throw "clip"}
$obj=[Runtime.Serialization.FormatterServices]::GetUninitializedObject($t)
$inst=[Reflection.BindingFlags]'NonPublic,Instance'
$t.GetField("personalKey",$inst).SetValue($obj,$dummy)
if($t.GetMethod("CanShare",$inst).Invoke($obj,@([IntPtr]1,0,0))){throw "implicit consent"}
$reject=[Func[bool]]{return $false}
$argv=[object[]]::new(5)
$argv[0]='{}';$argv[1]=$dummy;$argv[2]=[byte[]]@(0,1,2);$argv[3]='[]';$argv[4]=$reject
if($t.GetMethod("RequestPoint",$flags).Invoke($null,$argv) -ne -1){throw 'missing consent gate'}
"Crop scope and disabled image requests OK"
