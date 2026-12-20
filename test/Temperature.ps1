$ErrorActionPreference="Stop"
$type=[Reflection.Assembly]::LoadFile((Resolve-Path repo/out/app/IslandAssist.exe).Path).GetType("IslandAssist")
function Invoke-Sensor($name,[object[]]$parameters){$type.GetMethod($name,[Reflection.BindingFlags]"Static,NonPublic").Invoke($null,$parameters)}
$m=[IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew([Guid]::NewGuid().ToString(),4096)
$v=$m.CreateViewAccessor()
try{
 function Assert-Temp($expected){$out=Invoke-Sensor ReadCoreTemps @($v);if($expected -ne $out){throw "expected $expected got $out"}}
 Assert-Temp -1
 $v.Write(1536,[int]2);$v.Write(1540,[int]1)
 $v.Write(1544,[single]39);$v.Write(1548,[single]73); Assert-Temp 73
 $v.Write(2684,[byte]1);$v.Write(1548,[single]158);Assert-Temp 70
 $v.Write(2684,[byte]0);$v.Write(2685,[byte]1);$v.Write(1024,[int]100);Assert-Temp 61
 $v.Write(1536,[int]257); Assert-Temp -1
 foreach($case in @(@('/intelcpu/0','CPU Core #3',1),@('/amdcpu/0','Core (Tctl/Tdie)',3),@('/intelcpu/0','CPU Package',3),@('/gpu/0','CPU Package',0),@('/intelcpu/0','Core #1 Distance to TjMax',0))){
  if((Invoke-Sensor CpuChannel @($case[0],$case[1])) -ne $case[2]){throw $case[1]}
 }
 "10 fixtures OK"
 foreach($name in 'AfterburnerCpu','CoreTempCpu','CpuTemp'){"$name $(Invoke-Sensor $name @())"}
}finally{$v.Dispose();$m.Dispose()}
