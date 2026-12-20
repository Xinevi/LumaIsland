$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$t=[Reflection.Assembly]::LoadFile((Resolve-Path "$PSScriptRoot\..\out\app\IslandAssist.exe").Path).GetType('IslandAssist')
$flags=[Reflection.BindingFlags]'Static,NonPublic'
foreach($scale in 1.0,1.25,1.5){
 foreach($area in @([Drawing.Rectangle]::new(-1280,-55,1280,976),[Drawing.Rectangle]::new(0,0,1440,852))){
 $orig=[Drawing.Rectangle]::new([int]($area.Left+$area.Width/2-190*$scale),$area.Top+30,[int](380*$scale),[int](184*$scale))
 $z=$t.GetMethod('WindowZones',$flags).Invoke($null,@($area,$area,$scale,$false,$true))
 foreach($n in 0..6){
  if($t.GetMethod('SafeChoice',$flags).Invoke($null,@($n,$area,$orig,$z))){throw "unguarded $n"}
 }
 $pick=$t.GetMethod('Choose',$flags).Invoke($null,@($area,$orig,$z))
 if($pick -lt 7){throw "no safe row $pick"}
 $z.Add($area)
 $pick=$t.GetMethod('Choose',$flags).Invoke($null,@($area,$orig,$z))
 $rect=$t.GetMethod('Slot',$flags).Invoke($null,@($area,$orig,$pick))
 if($pick -lt 7 -or $z.chrome.Where({$_.IntersectsWith($rect)}).Count){throw "overlap $pick"}
 "ok width=$($area.Width) scale=$scale crowded=$pick rect=$rect"
 }
}
