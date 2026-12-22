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
 if(!$t.GetMethod('SafeChoice',$flags).Invoke($null,@($pick,$area,$orig,$z))){throw "no safe row $pick"}
 $z.Add($area)
 $pick=$t.GetMethod('Choose',$flags).Invoke($null,@($area,$orig,$z))
 $rect=$t.GetMethod('Slot',$flags).Invoke($null,@($area,$orig,$pick))
 if(!$area.Contains($rect) -or $z.chrome.Where({$_.IntersectsWith($rect)}).Count){throw "overlap $pick"}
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
if($slot.IntersectsWith($video) -or !$a.Contains($slot)){throw 'Discord tile overlap'}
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
# Check directional nudges including negative origins and odd widths.
$nearest=$t.GetMethod("NearestFree",$flags)
$slotMethod=$t.GetMethod("Slot",$flags)
foreach($a in @([Drawing.Rectangle]::new(-1280,-55,1280,976),[Drawing.Rectangle]::new(0,0,1440,852),[Drawing.Rectangle]::new(1440,265,1920,1032))){
 foreach($width in 151,320,475){
  $o=[Drawing.Rectangle]::new($a.Left+[math]::Floor(($a.Width-$width)/2),$a.Top+12,$width,44)
  $boxes=[System.Collections.Generic.List[System.Drawing.Rectangle]]::new()
  foreach($dx in -17,-1,1,9,25){
   $boxes.Clear()
   $x=if($dx -lt 0){$o.Right+$dx}else{$o.Left+$dx-75}
   $boxes.Add([Drawing.Rectangle]::new($x,$a.Top,75,100))
   $v=$nearest.Invoke($null,@($a,$o,$boxes))
   $q=$slotMethod.Invoke($null,@($a,$o,$v))
   if($q.Left -ne $o.Left+$dx -or $q.Top -ne $o.Top -or !$t.GetMethod("SafeChoice",$flags).Invoke($null,@($v,$a,$o,$boxes))){throw "wrong nudge $o $q $dx"}
  }
  $boxes.Clear()
  $boxes.Add([Drawing.Rectangle]::new($a.Left,$a.Top,$a.Width,19))
  $v=$nearest.Invoke($null,@($a,$o,$boxes));$q=$slotMethod.Invoke($null,@($a,$o,$v))
  if($q.Left -ne $o.Left -or $q.Top -ne $a.Top+19){throw "wrong vertical nudge"}
  $boxes.Add($a)
  if($nearest.Invoke($null,@($a,$o,$boxes)) -ne -1){throw "false free zone"}
  $boxes.Clear()
  if($top.Invoke($null,@($a,$o,$boxes)) -lt 0){throw "center unavailable"}
 }
}
"Nearest free point and recovery OK"
# Gemini returns a coordinate pair, with a local veto for overlap, distance and malformed data.
$a=[Drawing.Rectangle]::new(-1000,-60,1000,1000)
$o=[Drawing.Rectangle]::new(-600,-48,200,50)
$b=[System.Collections.Generic.List[Drawing.Rectangle]]::new()
$b.Add([Drawing.Rectangle]::new(-410,-60,150,200))
$near=$nearest.Invoke($null,@($a,$o,$b))
$parse=$t.GetMethod('ParsePoint',$flags)
$validate=$t.GetMethod('ValidatePoint',$flags)
foreach($bad in '0','[1200,1]','[-1,12]','[1.5,16]','[250,0,3]','[10,22] text'){
 if($parse.Invoke($null,@($bad)) -ne -1){throw "bad JSON accepted"}
}
foreach($bad in '[400,12]','[10,950]','[900,10]'){
 $raw=$parse.Invoke($null,@($bad))
 if($validate.Invoke($null,@($raw,$a,$o,$b,$near)) -ne -1){throw "unsafe point accepted"}
}
$raw=$parse.Invoke($null,@('[389,12]'))
$valid=$validate.Invoke($null,@($raw,$a,$o,$b,$near))
if($valid -eq $near -or $valid -lt 0){throw 'AI cannot use a custom coordinate'}
$b.Add([Drawing.Rectangle]::new(-611,-48,1,40))
if($validate.Invoke($null,@($raw,$a,$o,$b,$near)) -ne -1){throw 'stale point accepted'}
"Gemini free coordinates OK"
# The overlay can miss a panel border when UI Automation exposes just the edit field.
$panelOrigin=[Drawing.Rectangle]::new(560,12,320,44)
$band=[Drawing.Rectangle]::new(464,0,512,218)
$bmp=[Drawing.Bitmap]::new($band.Width,$band.Height)
$g=[Drawing.Graphics]::FromImage($bmp)
try{
 $g.Clear([Drawing.Color]::Black)
 $g.FillRectangle([Drawing.Brushes]::DimGray,96,132,320,44)
 $edges=$t.GetMethod('PanelEdges',$flags)
 if($edges.Invoke($null,@($bmp,$band,$panelOrigin,8)).Count){throw 'self-detection'}
 $g.FillRectangle([Drawing.Brushes]::MidnightBlue,0,92,512,51)
 $g.FillRectangle([Drawing.Brushes]::Black,0,100,512,35)
 $rows=$edges.Invoke($null,@($bmp,$band,$panelOrigin,8))
 $rows.Add([Drawing.Rectangle]::new(0,0,1440,86))
 $p=$nearest.Invoke($null,@($screen,$panelOrigin,$rows))
 $out=$slotMethod.Invoke($null,@($screen,$panelOrigin,$p))
 if($out.Top -ne 151 -or $out.Left -ne $panelOrigin.Left){throw "panel overlap $out"}
}finally{$g.Dispose();$bmp.Dispose()}
"Panel edges and self-exclusion OK"
foreach($cls in 'player-container style-scope ytd-reel-video-renderer','video-stream html5-main-video','html5-video-container','html5-video-player ytp-hide-controls'){
 if(!$t.GetMethod('VideoClass',$flags).Invoke($null,@($cls))){throw 'missing web player'}
}
$short=[Drawing.Rectangle]::new(571,122,406,712)
$zone=$t.GetMethod('WindowZones',$flags).Invoke($null,@([Drawing.Rectangle]::Empty,$screen,1.0,$false,$false))
$zone.ProtectVideo($short)
$zone.Reserve([Drawing.Rectangle]::new(0,0,1440,124))
$zone.Add([Drawing.Rectangle]::new(0,124,180,720))
$pick=$nearest.Invoke($null,@($screen,$panelOrigin,$zone))
$pos=$slotMethod.Invoke($null,@($screen,$panelOrigin,$pick))
if($pick -lt 0 -or $pos.IntersectsWith($short) -or $pos.Top -lt 124){throw 'portrait overlap'}
'Portrait video OK'
# Run the production decision logic on repeated scans with changing proposals.
$kind=$t.GetNestedType('PositionLatch',[Reflection.BindingFlags]'NonPublic')
$latch=[Activator]::CreateInstance($kind,$true)
$visible=$t.GetMethod('WindowZones',$flags).Invoke($null,@([Drawing.Rectangle]::Empty,$screen,1.0,$false,$false))
$middle=[Drawing.Rectangle]::new(620,10,170,58)
$visible.Add($middle)
$visible.controls.Add($middle)
$left=0x40000000 -bor (145 -shl 15) -bor 360
$right=0x40000000 -bor (145 -shl 15) -bor 1090
function Check-Decision([int]$current,[int]$suggestion,[long]$time,[int]$expected){
 $result=$latch.Resolve($current,$suggestion,$screen,$panelOrigin,$visible,[IntPtr]1,$time)
 if($result -ne $expected){throw "time $time expected $expected got $result"}
}
Check-Decision -1 $left 0 $left
foreach($i in 1..100){
 $suggestion=if($i%2){$right}else{4}
 Check-Decision $left $suggestion ($i*600) $left
}
$visible.Clear();$visible.controls.Clear()
Check-Decision $left 2 60500 $left
$visible.Add($middle)
Check-Decision $left $right 61200 $left
$visible.Clear()
Check-Decision $left 2 62000 $left
Check-Decision $left 2 62800 $left
Check-Decision $left 2 63600 2
# One visual flicker should not displace the settled island.
$visible.Add($middle)
Check-Decision 2 $right 64300 2
$visible.Clear()
Check-Decision 2 2 65100 2
$visible.Add($middle)
Check-Decision 2 $right 66000 2
Check-Decision 2 $right 66600 $right
# A new real button or video must interrupt even the settling delay.
$button=$slotMethod.Invoke($null,@($screen,$panelOrigin,$right))
$visible.controls.Add($button);$visible.Add($button)
Check-Decision $right $left 66700 $left
$visible.Clear();$visible.controls.Clear()
$visible.ProtectVideo($slotMethod.Invoke($null,@($screen,$panelOrigin,$left)))
Check-Decision $left 2 66800 2
"Position stability, center recovery and urgent controls OK"
$history=[Activator]::CreateInstance($t.GetNestedType('BrowserHistory',[Reflection.BindingFlags]'NonPublic'),$true)
function New-ScanBoxes {
 $set=$t.GetMethod('WindowZones',$flags).Invoke($null,@([Drawing.Rectangle]::Empty,$screen,1.0,$false,$false))
 return ,$set
}
$frame=New-ScanBoxes
$frame.ProtectVideo($short)
$null=$history.Filter([IntPtr]1,$screen,$frame,0)
$empty=New-ScanBoxes
if($history.Filter([IntPtr]1,$screen,$empty,700).video.Count -ne 1){throw 'empty UIA dropped video'}
$partial=New-ScanBoxes
$partial.Add($middle)
if($history.Filter([IntPtr]1,$screen,$partial,1800).video.Count -ne 1){throw 'first missing video sample'}
$next=New-ScanBoxes
$next.Add($middle)
if($history.Filter([IntPtr]1,$screen,$next,3200).video.Count -ne 0){throw 'video retained after removal'}
$null=$history.Filter([IntPtr]1,$screen,$frame,3400)
if($history.Filter([IntPtr]2,$screen,$empty,3500).video.Count -ne 0){throw 'video crossed windows'}
'Transient browser gaps OK'
# Split editor: title button on the left, actions on the right, text scrolled behind toolbar.
$work=[Drawing.Rectangle]::new(-1280,-55,1280,976)
$origin=[Drawing.Rectangle]::new(-800,-43,320,44)
$set=New-ScanBoxes
$bars=[Collections.Generic.List[Drawing.Rectangle]]::new()
$views=[Collections.Generic.List[Drawing.Rectangle]]::new()
$textRects=[Collections.Generic.List[Drawing.Rectangle]]::new()
$bars.Add([Drawing.Rectangle]::new(-987,-19,974,46))
$views.Add([Drawing.Rectangle]::new(-992,27,692,894))
$textRects.Add([Drawing.Rectangle]::new(-764,-41,427,77))
foreach($btn in @([Drawing.Rectangle]::new(-985,-16,258,40),[Drawing.Rectangle]::new(-340,-16,40,40))){
 $set.Add($btn);$set.controls.Add($btn)
}
$t.GetMethod('ResolveToolbars',$flags).Invoke($null,@($set,$bars,$views,$textRects))
$set.ReserveEdge([Drawing.Rectangle]::new(-896,-25,512,16))
$gap=$nearest.Invoke($null,@($work,$origin,$set))
$pos=$slotMethod.Invoke($null,@($work,$origin,$gap))
if($pos.Left -ne -727 -or $pos.Top -ne -43 -or $set.Where({$_.IntersectsWith($pos)}).Count){throw "missing toolbar gap $pos"}
$low=0x40000000 -bor (196 -shl 15) -bor 730
$latch=[Activator]::CreateInstance($kind,$true)
$null=$latch.Resolve(-1,$low,$work,$origin,$set,[IntPtr]1,0)
if($latch.Resolve($low,$gap,$work,$origin,$set,[IntPtr]1,3000) -ne $low){throw "toolbar flicker"}
if($latch.Resolve($low,$gap,$work,$origin,$set,[IntPtr]1,4600) -ne $gap){throw "stuck below toolbar"}
$set.Add($pos);$set.controls.Add($pos)
if($latch.Resolve($gap,$low,$work,$origin,$set,[IntPtr]1,4700) -ne $low){throw "toolbar button ignored"}
"Split editor gap and stable return OK"
# Animated scenery is not a HUD. Only persistent glyphs should move the pill.
$surface=$t.GetMethod('GameSurface',$flags)
if(!$surface.Invoke($null,@('CustomRender',$screen,$screen,$false,$false,$false))){throw 'fullscreen game'}
if($surface.Invoke($null,@('Chrome_WidgetWin_1',$screen,$screen,$false,$true,$false))){throw 'browser misclassified'}
$hud=[Activator]::CreateInstance($t.GetNestedType('HudHistory','NonPublic'),$true)
$frame=[Drawing.Bitmap]::new(1440,852)
$g=[Drawing.Graphics]::FromImage($frame)
$font=[Drawing.Font]::new('Segoe UI',17,[Drawing.FontStyle]::Bold)
$hudHome=[Drawing.Rectangle]::new(560,12,320,44)
$latch=[Activator]::CreateInstance($kind,$true)
$state=2
$moves=0
try{
 for($i=0;$i -lt 48;$i++){
  $g.Clear([Drawing.Color]::FromArgb(10+($i*17)%90,20,28))
  for($x=($i*7)%23;$x -lt 1440;$x+=23){$g.FillRectangle([Drawing.Brushes]::White,$x,0,4,100)}
  if($i -ge 20 -and $i -lt 32){
   $g.FillRectangle([Drawing.Brushes]::Black,442,12,556,44)
   $g.DrawString('SCORE   12345                 OBJECTIVE     100%',$font,[Drawing.Brushes]::White,445,16)
  }
  $set=New-ScanBoxes
  $here=$slotMethod.Invoke($null,@($screen,$hudHome,$state))
  $found=$hud.Read($frame,$screen,$screen,[Drawing.Rectangle]::Inflate($here,8,8),[IntPtr]3,$i*1200)
  $set.AddRange($found)
  $pick=2
  if($set.Where({$_.IntersectsWith($hudHome)}).Count){$pick=$nearest.Invoke($null,@($screen,$hudHome,$set))}
  $next=$latch.Resolve($state,$pick,$screen,$hudHome,$set,[IntPtr]3,$i*1200)
  if($state -ne $next){$moves++}
  $state=$next
  if(($i -lt 20 -or $i -ge 36) -and $state -ne 2){throw "scene displaced island $i"}
  if($i -ge 25 -and $i -lt 32 -and $state -eq 2){throw "HUD missed $i"}
 }
 if($moves -ne 2){throw "unexpected moves $moves"}
 '48 simulated frames OK: stable motion, HUD avoidance and return'
}finally{$font.Dispose();$g.Dispose();$frame.Dispose()}
