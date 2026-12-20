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
# A video tile outranks text even if no candidate is completely empty.
$a=[Drawing.Rectangle]::new(0,0,1600,900)
$o=[Drawing.Rectangle]::new(610,30,380,184)
$z=$t.GetMethod('WindowZones',$flags).Invoke($null,@($a,$a,1.0,$true,$false))
$video=[Drawing.Rectangle]::new(430,100,1170,800)
$z.ProtectVideo($video)
$z.Add([Drawing.Rectangle]::new(0,0,430,900))
$n=$t.GetMethod('Choose',$flags).Invoke($null,@($a,$o,$z))
$slot=$t.GetMethod('Slot',$flags).Invoke($null,@($a,$o,$n))
if($slot.IntersectsWith($video) -or $n -notin 4,7,10){throw 'Discord tile overlap'}
foreach($cls in 'tileChild_test','wrapper_random videoWrapper_test','pictureInPictureVideo'){
 if(!$t.GetMethod('VideoClass',$flags).Invoke($null,@($cls))){throw "Unrecognized $cls"}
}
if($t.GetMethod('VideoClass',$flags).Invoke($null,@('wrapper_random'))){throw 'False positive'}
'Discord layout OK'
# Toolbar controls at the edges leave a safe gap. A central field or video closes it.
foreach($area in @([Drawing.Rectangle]::new(-1280,-55,1280,976),[Drawing.Rectangle]::new(0,0,1440,852))){
 $centerRect=[Drawing.Rectangle]::new([int]($area.Left+$area.Width/2-190),$area.Top+30,380,184)
 $z=$t.GetMethod('WindowZones',$flags).Invoke($null,@($area,$area,1.0,$true,$true))
 $items=$t.GetMethod('WindowZones',$flags).Invoke($null,@([Drawing.Rectangle]::Empty,$area,1.0,$false,$false))
 $edge=[Drawing.Rectangle]::new($area.Right-120,$area.Top+10,100,40)
 $items.controls.Add($edge)
 $t.GetMethod('RevealCenter',$flags).Invoke($null,@($z,$area,$centerRect,$items))
 $z.Add($edge)
 $top=$t.GetMethod('TopCenter',$flags)
 if($top.Invoke($null,@($area,$centerRect,$z)) -ne 0){throw 'center not restored'}
 $offset=[Drawing.Rectangle]::new($area.Left+16,$area.Top+12,380,184)
 if($top.Invoke($null,@($area,$offset,$z)) -ne 2){throw 'center not preferred'}
 $input=[Drawing.Rectangle]::new($centerRect.Left+60,$centerRect.Top,120,36)
 $z.Add($input)
 if($top.Invoke($null,@($area,$centerRect,$z)) -ne -1){throw 'input overlap'}
 $null=$z.Remove($input)
 if($top.Invoke($null,@($area,$centerRect,$z)) -ne 0){throw 'center not available after input removed'}
 $z.ProtectVideo($centerRect)
 if($top.Invoke($null,@($area,$centerRect,$z)) -ne -1){throw 'stream overlap'}
 "center priority OK $area"
}
# Compact media must not inherit the full card's dimensions. A bottom editor,
# the project selector and the next line of chat all sit outside the pill.
$screen=[Drawing.Rectangle]::new(0,0,1440,852)
$compact=[Drawing.Rectangle]::new(560,12,320,44)
$panel=$t.GetMethod('WindowZones',$flags).Invoke($null,@($screen,$screen,1.0,$true,$true))
$items=$t.GetMethod('WindowZones',$flags).Invoke($null,@([Drawing.Rectangle]::Empty,$screen,1.0,$false,$false))
$button=[Drawing.Rectangle]::new(295,39,258,40)
$items.controls.Add($button)
$t.GetMethod('RevealCenter',$flags).Invoke($null,@($panel,$screen,$compact,$items))
$panel.Add($button);$panel.Add([Drawing.Rectangle]::new(496,77,730,98))
foreach($y in 738,608,650){
 $panel.Add([Drawing.Rectangle]::new(496,$y,736,836-$y))
 if($top.Invoke($null,@($screen,$compact,$panel)) -ne 0){throw 'compact player displaced by editor'}
}
$panel.Add($screen)
foreach($i in 1,3,4,5,6,7,9,10,12){$panel.Add($t.GetMethod('Slot',$flags).Invoke($null,@($screen,$compact,$i)))}
if($t.GetMethod('Choose',$flags).Invoke($null,@($screen,$compact,$panel)) -in 8,11){throw 'interior slot'}
'Compact editor OK'
