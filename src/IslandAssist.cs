using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Automation;
using System.Linq;
using System.Drawing;
using System.IO;
using Accessibility;
using Microsoft.Win32;
using A=System.Windows.Automation.AutomationElement;
using CT=System.Windows.Automation.ControlType;
using Timer=System.Windows.Forms.Timer;
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:System.Reflection.AssemblyVersion("1.0.6.0")]
sealed partial class IslandAssist:NativeWindow {
 const int Msg=0x8492;
 IntPtr host;
 uint hostPid;
 readonly int selfPid=Process.GetCurrentProcess().Id;
 string lastApp="";
 int anchorX,anchorY,measured=-1;
 bool ready;
 volatile bool busy;
 IntPtr slowH;
 DateTime retry;
 volatile int generation;
 int jobState,reported=-1;
 DateTime nextScan,returnAfter,earliestRescan;
 volatile int scanMs=1800;
 IntPtr observed;
 IntPtr settledWindow;
 string settledBody,jobBody;
 void State(int value){if(reported!=value){reported=value;Reply(35,value);}}
 int pending;
 delegate void Callback(IntPtr hook,uint ev,IntPtr hwnd,int obj,int child,uint thread,uint tick);
 Callback onEvent;
 List<IntPtr> hooks=new List<IntPtr>();
 Timer delay=new Timer(), alive=new Timer();
 [DllImport("user32")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Callback fn,uint pid,uint tid,uint flags);
 [DllImport("user32")]static extern bool UnhookWinEvent(IntPtr hook);
 [DllImport("user32")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32")]static extern IntPtr GetAncestor(IntPtr h,uint flags);
 [DllImport("user32")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
 [DllImport("user32")]static extern bool IsWindow(IntPtr hwnd);
 [DllImport("user32")]static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32")]static extern bool SetForegroundWindow(IntPtr hwnd);
 [DllImport("user32")]static extern bool ShowWindowAsync(IntPtr hwnd,int cmd);
 [DllImport("user32")]static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
 [DllImport("user32")]static extern bool SetProcessDpiAwarenessContext(IntPtr c);
 [DllImport("user32")]static extern bool GetWindowRect(IntPtr hwnd,out Box rect);
 [StructLayout(LayoutKind.Sequential)]struct Box{public int L,T,R,B;}
 [DllImport("nvml.dll")]static extern int nvmlInit_v2();
 [DllImport("nvml.dll")]static extern int nvmlDeviceGetHandleByIndex_v2(uint i,out IntPtr d);
 [DllImport("nvml.dll")]static extern int nvmlDeviceGetTemperature(IntPtr d,uint t,out uint v);
 [DllImport("nvml.dll")]static extern int nvmlShutdown();
 [DllImport("kernel32")]static extern bool SetDefaultDllDirectories(uint flags);
 static IntPtr gpu;
 static bool init;
 static int Temp(){
  try{
   if(!init){if(nvmlInit_v2()!=0)return -1;init=true;}
   if(gpu==IntPtr.Zero && nvmlDeviceGetHandleByIndex_v2(0,out gpu)!=0)return -1;
   uint t; if(nvmlDeviceGetTemperature(gpu,0,out t)==0&&t<130)return (int)t;
  }catch{}return -1;
 }
 static PropertyCondition Is(CT t){return new PropertyCondition(A.ControlTypeProperty,t);}
 static A[] All(A root,Condition c){return root.FindAll(TreeScope.Descendants,c).Cast<A>().ToArray();}
 static bool Invoke(A a){object o;if(a!=null&&a.Current.IsEnabled&&a.TryGetCurrentPattern(TogglePattern.Pattern,out o)){((TogglePattern)o).Toggle();return true;}if(a!=null&&a.Current.IsEnabled&&a.TryGetCurrentPattern(InvokePattern.Pattern,out o)){((InvokePattern)o).Invoke();return true;}return false;}
 // Windows and Chromium can omit caption and toolbar buttons from UIA.
 // Keep their geometry separate from ordinary labels even on crowded screens.
 sealed class Obstacles:List<Rectangle>{
  public readonly List<Rectangle> chrome=new List<Rectangle>(),controls=new List<Rectangle>();
  public Rectangle header;
  public readonly List<Rectangle> video=new List<Rectangle>();
  public void ProtectVideo(Rectangle r){
   if(video.Contains(r))return;
   video.Add(r);Add(r);
  }
  public void Reserve(Rectangle r){if(r.Width>0&&r.Height>0){chrome.Add(r);Add(r);}}
 }
 [DllImport("user32")]static extern uint GetDpiForWindow(IntPtr h);
 static Obstacles WindowZones(Rectangle win,Rectangle area,double scale,bool caption,bool editor){
  var zones=new Obstacles();
  if(win.Width<150||win.Height<70)return zones;
  int top=Math.Max(win.Top,area.Top-12);
  int right=Math.Min(win.Right,area.Right+12);
  if(caption||editor||win.Width>=area.Width*.75&&win.Height>=area.Height*.6){
   zones.Reserve(Rectangle.Intersect(area,Rectangle.FromLTRB(right-(int)(206*scale),top,right,top+(int)(90*scale))));
   if(win.Width>460*scale&&win.Height>300*scale){
    zones.header=Rectangle.Intersect(area,Rectangle.FromLTRB(win.Left,top,win.Right,top+(int)((editor?100:82)*scale)));
    zones.Reserve(zones.header);
   }
  }
  if(editor&&win.Height>430*scale){
   // Preserve the composer and its submit/attachment controls.
   int bottom=Math.Min(area.Bottom,win.Bottom);
   zones.Reserve(Rectangle.Intersect(area,Rectangle.FromLTRB(win.Left,bottom-(int)(165*scale),win.Right,bottom)));
  }
  return zones;
 }
 // Open just the central gap when the UI provider exposes the toolbar.
 // Keep the conservative full band if the accessibility tree is incomplete.
 static void RevealCenter(Obstacles zones,Rectangle area,Rectangle original,Obstacles items){
  var band=zones.header;
  if(band.IsEmpty||!items.controls.Any(b=>b.IntersectsWith(band)&&b.Height<=band.Height*2))return;
  var center=Slot(area,original,2);
  if(!area.Contains(center)||center.Left<=band.Left||center.Right>=band.Right)return;
  zones.chrome.Remove(band);zones.Remove(band);
  zones.Reserve(Rectangle.FromLTRB(band.Left,band.Top,center.Left,band.Bottom));
  zones.Reserve(Rectangle.FromLTRB(center.Right,band.Top,band.Right,band.Bottom));
 }
 static int TopCenter(Rectangle area,Rectangle original,List<Rectangle> boxes){
  if(Math.Abs(original.Left+original.Width/2-(area.Left+area.Width/2))<=1&&
     original.Top>=area.Top&&original.Top<=area.Top+48&&SafeChoice(0,area,original,boxes))return 0;
  return SafeChoice(2,area,original,boxes)?2:-1;
 }
 static int Choose(Rectangle area,Rectangle original,List<Rectangle> boxes){
  if(area.Contains(original)&&!boxes.Any(r=>r.IntersectsWith(original)))return 0;
  var z=boxes as Obstacles;
  int best=0,bestRank=int.MaxValue;double min=double.MaxValue;
  for(int i=-1;i<12;i++){
   if(i==7||i==10)continue; // no automatic placement over the middle of a document
   Rectangle q=Slot(area,original,i+1);
   if(!area.Contains(q))continue;
   int rank=z==null?0:(z.chrome.Any(r=>r.IntersectsWith(q))?4:0)
     +(z.video.Any(r=>r.IntersectsWith(q))?2:0)+(z.controls.Any(r=>r.IntersectsWith(q))?1:0);
   if(rank>bestRank)continue;
   double score=(Math.Abs(q.Left-original.Left)+Math.Abs(q.Top-original.Top))*.001+(i>=6?10:0);
   if(i>=6&&i%3==1)score+=4; // Avoid the middle of the document on ties.
   if(z!=null&&z.video.Count>0){
    foreach(var frame in z.video){
     var overlap=Rectangle.Intersect(q,frame);
     score+=(double)overlap.Width*overlap.Height*1000;
    }
    if(i>=0&&i%3==1)score+=100000;
   }
   foreach(Rectangle r in boxes){var a=Rectangle.Intersect(q,r);score+=(double)a.Width*a.Height;}
   if(rank<bestRank||score<min){bestRank=rank;min=score;best=i+1;}
  }return best;
 }
 static List<Rectangle> Bounds(IntPtr h){return ReadBounds(h,false);}
 static bool VideoClass(string cls){
  if(String.IsNullOrEmpty(cls))return false;
  foreach(string part in cls.Split(' ')){
   string role=part.Split('_')[0];
   if(role=="videoWrapper"||role=="tileChild"||role=="streamVideo"||role=="pictureInPictureVideo")return true;
  }
  return false;
 }
 static Obstacles ReadBounds(IntPtr h,bool discord){
  var rects=new Obstacles();
  var req=new CacheRequest();req.Add(A.BoundingRectangleProperty);req.Add(A.IsOffscreenProperty);req.Add(A.ControlTypeProperty);
  if(discord)req.Add(A.ClassNameProperty);
  req.AutomationElementMode=AutomationElementMode.None;
  var root=A.FromHandle(h);
  using(req.Activate()){
   Condition filter=new OrCondition(Is(CT.Edit),Is(CT.Button),Is(CT.ComboBox),Is(CT.SplitButton),
     Is(CT.CheckBox),Is(CT.RadioButton),Is(CT.TabItem),Is(CT.MenuItem),Is(CT.Hyperlink),Is(CT.Slider),
     Is(CT.ProgressBar),Is(CT.Spinner),Is(CT.StatusBar),Is(CT.Text));
   if(discord)filter=new OrCondition(filter,Is(CT.Group),Is(CT.Image),Is(CT.Pane),Is(CT.Custom));
   foreach(A c in All(root,filter)){
    var b=c.Cached.BoundingRectangle;if(b.IsEmpty||c.Cached.IsOffscreen||b.Width<3||b.Height<3)continue;
    if(c.Cached.ControlType==CT.Text && (b.Height>100||b.Width>800))continue;
    var box=Rectangle.FromLTRB((int)Math.Floor(b.Left)-6,(int)Math.Floor(b.Top)-6,(int)Math.Ceiling(b.Right)+6,(int)Math.Ceiling(b.Bottom)+6);
    if(discord){
     var type=c.Cached.ControlType;
     if(b.Width>=96&&b.Height>=54&&VideoClass(c.Cached.ClassName)){
      rects.ProtectVideo(box);continue;
     }
     if(type==CT.Group||type==CT.Image||type==CT.Pane||type==CT.Custom)continue;
    }
    rects.Add(box);
    if(c.Cached.ControlType!=CT.Text)rects.controls.Add(box);
   }
  }return rects;
 }
 const string Pref=@"HKEY_CURRENT_USER\Software\LumaIsland\Positions";
 void Reply(int op,int n){PostMessage(host,Msg,(IntPtr)op,(IntPtr)n);}
 int fullW=380,fullH=184,completed,compactW,compactH;
 IntPtr jobWindow,jobTarget;
 string jobKey;
 readonly Dictionary<string,int> positions=new Dictionary<string,int>();
 [DllImport("user32")]static extern bool IsWindowVisible(IntPtr h);
 delegate bool EnumFn(IntPtr h,IntPtr data);
 [DllImport("user32")]static extern bool EnumWindows(EnumFn f,IntPtr data);
 [DllImport("user32")]static extern IntPtr GetWindow(IntPtr h,uint cmd);
 [DllImport("dwmapi")]static extern int DwmGetWindowAttribute(IntPtr h,int code,out int val,int size);
 static bool Overlay(IntPtr h){
   var c=new System.Text.StringBuilder(128);GetClassName(h,c,c.Capacity);
   string cls=c.ToString();return cls=="DynamicIslandBackdrop"||cls=="Windhawk.DynamicIslandForWindows"||cls=="LumaIsland.Overlay"||cls=="Shell_TrayWnd"||cls=="Shell_SecondaryTrayWnd"||cls=="tooltips_class32";
 }
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,System.Text.StringBuilder name,int max);
 static Rectangle Slot(Rectangle area,Rectangle origin,int n){
  if(n==0)return origin;
  int i=n-1;
  return new Rectangle(i%3==0?area.Left+16:i%3==1?area.Left+(area.Width-origin.Width)/2:area.Right-origin.Width-16,
    i<3?area.Top+12:i<6?area.Bottom-origin.Height-12:area.Top+(area.Height-origin.Height)*(i<9?1:2)/3,origin.Width,origin.Height);
 }
 // When focus is on the other monitor, inspect the visible window under
 // the island instead of inspecting the full-screen game or resetting home.
 IntPtr UnderIsland(Rectangle area){
  IntPtr found=IntPtr.Zero;
  var home=Origin();var current=Slot(area,home,Math.Max(0,measured));
  EnumWindows(delegate(IntPtr q,IntPtr unused){
   Box b;uint owner;int cloaked;
   if(q==host||!IsWindowVisible(q)||IsIconic(q)||!GetWindowRect(q,out b))return true;
   var r=Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
   if(r.Width<65||r.Height<30||(!r.IntersectsWith(home)&&!r.IntersectsWith(current)))return true;
   GetWindowThreadProcessId(q,out owner);
   if(owner==hostPid||Overlay(q)||DwmGetWindowAttribute(q,14,out cloaked,4)!=0||cloaked!=0)return true;
   var cls=new System.Text.StringBuilder(96);GetClassName(q,cls,96);
   if(cls.ToString()=="WorkerW"||cls.ToString()=="Progman")return true;
   found=q;return false;
  },IntPtr.Zero);
  return found;
 }
 void Watch(IntPtr hook,uint ev,IntPtr h,int id,int child,uint thread,uint tick){
  if(!ready||h==IntPtr.Zero||h==host)return;
  if(ev>=0x8000&&h!=observed&&h!=GetForegroundWindow()){
   var root=GetAncestor(h,2);
   if(root==IntPtr.Zero||(root!=observed&&root!=GetForegroundWindow()))return;
   // Child show/hide and layout changes must not restart the top-level
   // move debounce continuously while a progress indicator is animated.
   if(!delay.Enabled)delay.Start();
   return;
  }
  if(ev==3||(ev==0x800B&&id==0)){generation++;delay.Stop();}
  if(!delay.Enabled)delay.Start();
 }
 Rectangle Origin(){
  int width=compactW>0?compactW:fullW,height=compactH>0?compactH:fullH;
  return new Rectangle(anchorX-width/2,anchorY,width,height);
 }
 void Check(){
  delay.Stop();
  var area=Screen.FromPoint(new Point(anchorX,anchorY)).WorkingArea;
  IntPtr fg=GetForegroundWindow(),h=fg;Box w;
  if(!GetWindowRect(h,out w))return;
  var intersection=Rectangle.Intersect(Rectangle.FromLTRB(w.L,w.T,w.R,w.B),area);
  if(intersection.Width<16||intersection.Height<16){
   h=UnderIsland(area);
   if(h==IntPtr.Zero||!GetWindowRect(h,out w)){
    generation++;observed=IntPtr.Zero;State(0);
    int center=TopCenter(area,Origin(),new List<Rectangle>());
    if(center>=0&&!CursorInPill()&&DateTime.UtcNow>=returnAfter)Place(center);
    return;
   }
  }
  observed=h;
  if(fg==jobWindow&&h==jobTarget&&DateTime.UtcNow<earliestRescan){delay.Start();return;}
  uint pid;GetWindowThreadProcessId(h,out pid);
  if(pid==0||pid==hostPid||pid==selfPid||IsIconic(h)||Overlay(h))return;
  string name;
  try{using(var p=Process.GetProcessById((int)pid))name=p.ProcessName;}catch{return;}
  if(name=="ShellExperienceHost"||name=="StartMenuExperienceHost"||name=="SearchHost")return;
  var win=Rectangle.FromLTRB(w.L,w.T,w.R,w.B);
  // Switching to the other screen must not reset this screen's placement.
  if(!win.IntersectsWith(area)){State(0);return;}
  lastApp=name;
  var saved=Registry.GetValue(Pref,name,0);
  int preferred=saved is int&&(int)saved>0&&(int)saved<=6?(int)saved:0;
  var original=Origin();var key=name+"|"+area+"|"+original;
  int last;bool known=positions.TryGetValue(key,out last);
  bool editor=name.Equals("Codex",StringComparison.OrdinalIgnoreCase)||name.Equals("ChatGPT",StringComparison.OrdinalIgnoreCase);
  var blockers=WindowZones(win,area,Math.Max(1,GetDpiForWindow(h)/96.0),(GetWindowLong(h,-16)&0xC00000)!=0,editor);
  bool atRisk=!SafeChoice(Math.Max(0,measured),area,original,blockers);
  // Revalidate a centered island with the actual controls before moving it.
  if(atRisk&&(measured==0||measured==2)&&!blockers.header.IsEmpty){
   var current=Slot(area,original,measured);
   if(Math.Abs(current.Left+current.Width/2-(area.Left+area.Width/2))<=1&&
      !blockers.chrome.Any(r=>r!=blockers.header&&r.IntersectsWith(current)))atRisk=false;
  }
  if(atRisk){
   // Do not wait for a slow accessibility provider to uncover system controls.
   int escape=known&&SafeChoice(last,area,original,blockers)?last:
     editor&&SafeChoice(9,area,original,blockers)?9:Choose(area,original,blockers);
   Place(escape);State(0);
  }
  if(busy){pending=1;return;}
  int epoch=++generation;
  if(preferred!=0&&!smartLayout&&SafeChoice(preferred,area,original,blockers)){State(0);Place(preferred);return;}
  if(h==slowH&&DateTime.UtcNow<retry)return;
  if(CursorInPill())return;
  busy=true;jobWindow=fg;jobTarget=h;jobKey=key;jobState=0;jobBody=null;
  bool tracking=true;
  nextScan=DateTime.UtcNow.AddMilliseconds(scanMs);
  ThreadPool.QueueUserWorkItem(delegate{
   int result=Math.Max(0,measured);var cost=Stopwatch.StartNew();
   try{
    // Owned palettes and small topmost windows can obscure either candidate.
    EnumWindows(delegate(IntPtr q,IntPtr unused){
      Box b;uint owner;GetWindowThreadProcessId(q,out owner);int cloaked;
      if(q!=h&&q!=host&&owner!=hostPid&&IsWindowVisible(q)&&!IsIconic(q)&&
         (GetWindow(q,4)==h||(GetWindowLong(q,-20)&8)!=0)&&
         DwmGetWindowAttribute(q,14,out cloaked,4)==0&&cloaked==0&&GetWindowRect(q,out b)&&!Overlay(q)){
         var r=Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
         if(r.Width>=65&&r.Height>=30&&r.Width*r.Height<area.Width*area.Height*.7&&area.IntersectsWith(r))blockers.Add(r);
      }
      return true;
    },IntPtr.Zero);
    if(tracking||win.IntersectsWith(original)||win.IntersectsWith(Slot(area,original,2))||blockers.Any(b=>b.IntersectsWith(original))){
     var items=ReadBounds(h,name.StartsWith("Discord",StringComparison.OrdinalIgnoreCase));
     RevealCenter(blockers,area,original,items);
     blockers.video.AddRange(items.video);
     blockers.AddRange(items);blockers.controls.AddRange(items.controls);
    }
    scanMs=(int)Math.Max(2200,Math.Min(8500,cost.ElapsedMilliseconds*20));
    if(cost.ElapsedMilliseconds>900){slowH=h;retry=DateTime.UtcNow.AddSeconds(20);}
    int center=TopCenter(area,original,blockers);
    if(preferred!=0&&SafeChoice(preferred,area,original,blockers))result=preferred;
    else if(center>=0){
     result=center;
     if(measured>=0&&measured!=center&&DateTime.UtcNow<returnAfter&&SafeChoice(measured,area,original,blockers))result=measured;
    }else{
     result=Choose(area,original,blockers);
     if(known&&result!=0&&SafeChoice(last,area,original,blockers))result=last;
     else if(result!=0&&measured>0&&SafeChoice(measured,area,original,blockers))result=measured;
     if(epoch==generation&&fg==GetForegroundWindow())result=Suggest(area,original,blockers,result,epoch,h);
    }
   }catch{scanMs=5000;}
   earliestRescan=DateTime.UtcNow.AddMilliseconds(Math.Max(520,Math.Min(1600,cost.ElapsedMilliseconds*6)));
   completed=epoch;
   if(epoch==generation&&GetForegroundWindow()==fg&&observed==h)PostMessage(Handle,Msg,(IntPtr)11,(IntPtr)result);
   busy=false;PostMessage(Handle,Msg,(IntPtr)12,IntPtr.Zero);
  });
 }
 [DllImport("user32",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr h,int index);
 [DllImport("user32",EntryPoint="WindowFromPoint")]static extern IntPtr HitWindow(Point point);
 bool CursorInPill(){
  // The expanded footprint is much larger than the idle pill. Only pause
  // repositioning when the pointer actually hits the overlay or its backdrop.
  IntPtr hit=HitWindow(Cursor.Position);
  if(hit==host)return true;
  uint pid;GetWindowThreadProcessId(hit,out pid);
  return pid==hostPid&&Overlay(hit);
 }

 void Place(int n){if(measured!=n){Reply(2,n);measured=n;returnAfter=DateTime.UtcNow.AddMilliseconds(950);}}
 // Read only the accessibility subtree labelled Player, never the recommendations.
 sealed class PlayerReading {
  public string title;
  public bool? playing;
  public IAccessible previous,toggle,next,repeatButton,volume;
  public int repeat=-1;
  public int budget=1800;
  public bool Walk(IAccessible a,int depth,bool inside){
   if(a==null||depth>32||--budget<0)return false;
   try{
    int role=Convert.ToInt32(a.get_accRole(0));
    if(!inside&&(role==16||role==20)){
     string label=a.get_accName(0);
     if(label=="Плеер"||label=="Player")inside=true;
    }
    if(role==43){
     if(inside&&(Convert.ToInt32(a.get_accState(0))&0x8001)==0){
      switch(a.get_accName(0)){
       case "Воспроизведение":case "Воспроизвести":case "Play":playing=false;toggle=a;break;
       case "Пауза":case "Pause":playing=true;toggle=a;break;
       case "Повтор":case "Repeat":repeat=0;repeatButton=a;break;
       case "Повтор списка воспроизведения":case "Repeat playlist":case "Repeat queue":repeat=1;repeatButton=a;break;
       case "Повтор трека":case "Repeat track":case "Repeat song":repeat=2;repeatButton=a;break;
       case "Предыдущая песня":case "Previous track":previous=a;break;
       case "Следующая песня":case "Next track":next=a;break;
      }
     }
     return false;
    }
    if(inside&&role==51){
     var label=a.get_accName(0);
     if(label=="Управление громкостью"||label=="Volume control"||label=="Volume")volume=a;
    }
    if(inside&&role==41&&title==null){
     var n=(a.get_accName(0)??"").Trim();
     if(n.Length>0&&n.Length<240&&!n.EndsWith("%")&&!n.Contains("\n"))title=n;
    }
    int count=Math.Min(a.accChildCount,160),got;
    if(count>0){
     var children=new object[count];
     if(AccessibleChildren(a,0,count,children,out got)>=0)
      for(int i=0;i<got&&budget>0;i++){
       var child=children[inside?i:got-1-i] as IAccessible;
       if(Walk(child,depth+1,inside)&&!inside)return true;
      }
    }
    return inside&&playing.HasValue;
   }catch{return false;}
  }
 }
 static PlayerReading ReadPlayer(){
  foreach(var h in YandexWindows()){
   foreach(var w in new[]{FindWindowEx(h,IntPtr.Zero,"Chrome_RenderWidgetHostHWND",null),h}){
    if(w==IntPtr.Zero)continue;
    var iid=typeof(IAccessible).GUID;IAccessible root;
    if(AccessibleObjectFromWindow(w,0xfffffffc,ref iid,out root)!=0)continue;
    var result=new PlayerReading();
    result.Walk(root,0,false);
    if(result.playing.HasValue||result.repeatButton!=null||result.volume!=null)return result;
   }
  }
  return null;
 }
 [StructLayout(LayoutKind.Sequential)]
 struct PlayerCopy {public IntPtr id;public int size;public IntPtr payload;}
 [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
 static extern IntPtr DeliverPlayer(IntPtr hwnd,int msg,IntPtr sender,ref PlayerCopy data,uint flags,uint timeout,out IntPtr result);
 // Operate only the in-app slider. Never change an endpoint or mixer session.
 static RangeValuePattern SpotifyVolume(){
  var hwnd=Find("Spotify");
  if(hwnd==IntPtr.Zero)return null;
  var root=A.FromHandle(hwnd);
  var sliders=root.FindAll(TreeScope.Descendants,new PropertyCondition(A.ControlTypeProperty,CT.Slider));
  foreach(A slider in sliders){
   var name=slider.Current.Name;
   if(name!="Изменение громкости"&&name!="Громкость"&&name!="Volume"&&name!="Change volume"&&name!="Volume control")continue;
   object value;
   if(!slider.TryGetCurrentPattern(RangeValuePattern.Pattern,out value))continue;
   var range=(RangeValuePattern)value;
   var info=range.Current;
   if(info.Minimum==0&&info.Maximum>0&&!info.IsReadOnly)return range;
  }
  return null;
 }
 static double ReadVolume(IAccessible slider){
  double x;
  if(!Double.TryParse(slider.get_accValue(0),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out x)||!(x>=0&&x<=1))throw new InvalidDataException();
  return x;
 }
 static int AppVolume(int app,int delta){
  Func<double> read;
  Action<double> write;
  if(app==1){
   var slider=SpotifyVolume();if(slider==null)return -1;
   double max=slider.Current.Maximum;
   read=()=>slider.Current.Value/max;
   write=x=>slider.SetValue(x*max);
  }else if(app==2){
   var player=ReadPlayer();if(player==null||player.volume==null)return -1;
   var slider=player.volume;
   read=()=>ReadVolume(slider);
   write=x=>slider.set_accValue(0,x.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
  }else return -1;
  double current=read();
  if(delta!=0){
   double start=delta>0?Math.Floor(current*10+.0001):Math.Ceiling(current*10-.0001);
   double target=Math.Max(0,Math.Min(10,start+delta))/10.0;
   write(target);
   for(int i=0;i<5;i++){
    Thread.Sleep(i==0?65:180);
    current=read();
    if(Math.Abs(current-target)<.005)break;
   }
  }
  return (int)Math.Round(current*10,MidpointRounding.AwayFromZero);
 }
 readonly int[] volumeBusy=new int[3],volumeSteps=new int[3];
 void UpdateAppVolume(int app,int delta){
  if(app<1||app>2||Math.Abs(delta)>1)return;
  Interlocked.Add(ref volumeSteps[app],delta);
  if(Interlocked.Exchange(ref volumeBusy[app],1)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
   do{
    int level=-1;
    try{level=AppVolume(app,Interlocked.Exchange(ref volumeSteps[app],0));}catch{}
    if(!closing)Reply(39,app|((level+1)<<16));
    Interlocked.Exchange(ref volumeBusy[app],0);
   }while(!closing&&Volatile.Read(ref volumeSteps[app])!=0&&Interlocked.Exchange(ref volumeBusy[app],1)==0);
  });
 }
 int checkingRepeat,changingRepeat;
 void YandexRepeat(bool change){
  if(change){
   if(Interlocked.Exchange(ref changingRepeat,1)!=0)return;
  }else if(Volatile.Read(ref changingRepeat)!=0||Interlocked.Exchange(ref checkingRepeat,1)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
   int mode=-1;
   try{
    var player=ReadPlayer();
    if(player==null||player.repeatButton==null||closing)return;
    mode=player.repeat;
    if(change){
     player.repeatButton.accDoDefaultAction(0);
     for(int i=0;i<3&&!closing;i++){
      Thread.Sleep(i==0?260:500);
      var updated=ReadPlayer();
      if(updated!=null&&updated.repeat>=0&&updated.repeat!=mode){mode=updated.repeat;break;}
     }
    }
   }catch{mode=-1;}
   finally{
    if(!closing&&(change||Volatile.Read(ref changingRepeat)==0))Reply(38,mode+1);
    if(change)Interlocked.Exchange(ref changingRepeat,0);else Interlocked.Exchange(ref checkingRepeat,0);
   }
  });
 }
 int probing,controlling;
 void PlayerProbe(int command){
  if(command<0){if(Interlocked.Exchange(ref probing,1)!=0)return;}
  else if(Interlocked.Exchange(ref controlling,1)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
   try{
    var reading=ReadPlayer();
    if(closing)return;
    if(command>=0){
     if(reading==null)return;
     var button=command==0?reading.previous:command==1?reading.toggle:reading.next;
     if(button!=null)button.accDoDefaultAction(0);
     Thread.Sleep(450);
     reading=ReadPlayer();
    }
    string value=reading==null||!reading.playing.HasValue||string.IsNullOrWhiteSpace(reading.title)?"--":(reading.playing.Value?"1":"0")+reading.title;
    var packet=new PlayerCopy{id=(IntPtr)106,size=value.Length*2,payload=Marshal.StringToHGlobalUni(value)};
    try{
     IntPtr result;
     if(!closing)DeliverPlayer(host,0x4A,Handle,ref packet,2,500,out result);
    }finally{Marshal.FreeHGlobal(packet.payload);}
   }catch{}finally{if(command<0)Interlocked.Exchange(ref probing,0);else Interlocked.Exchange(ref controlling,0);}
  });
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==0x004A){ReceiveMenu(ref m);return;}
  if(m.Msg!=Msg){base.WndProc(ref m);return;}
  int v=unchecked((int)m.LParam.ToInt64());
  try{switch(m.WParam.ToInt32()){
    case 39:if(v>=9&&v<=21){int app=(v+1)/10;UpdateAppVolume(app,v-10*app);}break;
    case 38:YandexRepeat(v==1);break;
    case 36:PlayerProbe(-1);break;
    case 37:if(v>=0&&v<=2)PlayerProbe(v);break;
    case 1:ReadTemps();break;
    case 2:RememberPosition(lastApp,v);break;
    case 25:ShowSection(v);break;
    case 26:
     if(v<0){Note(Tr("Нет свободной клавиши. Распознавание доступно в меню «Инструменты».","No free shortcut. Song recognition is in Tools."));break;}
     var combo=((v&2048)!=0?"Win + ":"")+((v&512)!=0?"Ctrl + ":"")+((v&256)!=0?"Alt + ":"")+((v&1024)!=0?"Shift + ":"")+(char)(v&255);
     Note(Tr("Сочетание занято. Для распознавания музыки ","Shortcut in use. Song recognition ")+((v&65536)!=0?Tr("на этот сеанс ","for this session "):"")+Tr("выбрано ","now uses ")+combo+".");
     break;
    case 8:Bluetooth(new Point((short)v,(short)(v>>16)));break;
    case 9:Wave();break;
    case 10:anchorX=(short)v;anchorY=(short)(v>>16);ready=true;generation++;delay.Stop();delay.Start();break;
    case 11:if(completed==generation && jobWindow==GetForegroundWindow()&&jobTarget==observed){if(!CursorInPill()){
      Place(v);State(jobState);settledWindow=observed;settledBody=jobBody;
      if(jobKey!=null){if(positions.Count>=256)positions.Clear();positions[jobKey]=v;}
    }else delay.Start();}break;
    case 12:if(pending!=0){pending=0;delay.Start();}break;
    case 13:fullW=Math.Max(100,(int)(ushort)v);fullH=Math.Max(44,v>>16);break;
    case 15:
     compactW=Math.Max(1,(int)(ushort)v);compactH=Math.Max(1,v>>16);
     generation++;delay.Stop();delay.Start();break;
    case 31:ReportPanel();break;
    case 32:ConfigureGemini();break;
    case 33:UpdateCheck();break;
    case 34:if(smartLayout){State(4);if(!warned){warned=true;Note(Tr("Gemini недоступен. Положение выбирается локально.","Gemini unavailable. Using local placement."));}}break;
    case 35:if(smartLayout&&generation==v){delay.Stop();delay.Start();}break;
    case 27:ReportPanel();if(v!=0)Note(updateStatus+Tr(". Работает установленная версия.",". The installed version is running."));break;
    case 20:SettingsForm();break;
    case 21:OpenKde();break;
    case 22:case 23:Launch(m.WParam.ToInt32()==22?2:1,v);break;

    case 29:if(v==0||playerRequest==v){PlayerTrace("session or cancellation");playerRequest=0;}break;
    case 30:QueryPlayers();break;
    case 24:Note(Tr("Плеер не открыл медиасеанс. Включите трек в самом приложении.","No media session. Start a track in the player."));break;
  }}catch{}
 }
 IslandAssist(IntPtr h){
  host=h;GetWindowThreadProcessId(host,out hostPid);
  CreateHandle(new CreateParams{Caption="Island Assist",Parent=(IntPtr)(-3)});
  delay.Interval=280;delay.Tick+=delegate{Check();};InitTray();
  alive.Interval=650;alive.Tick+=delegate{uint pid;GetWindowThreadProcessId(host,out pid);if(pid!=hostPid||!IsWindow(host))Application.ExitThread();};alive.Start();
  alive.Tick+=delegate{
   if(ready&&!closing&&DateTime.UtcNow>=nextScan){
    nextScan=DateTime.UtcNow.AddMilliseconds(scanMs);Check();
   }
  };
  onEvent=Watch;
  foreach(uint ev in new uint[]{3,11,0x8005,0x800B,0x12,0x8002,0x8003,0x8004,0x0115})hooks.Add(SetWinEventHook(ev,ev,IntPtr.Zero,onEvent,0,0,2));
  ReportKey();Reply(0,Handle.ToInt32());
 }
 static IntPtr Find(string name){
  foreach(var p in Process.GetProcessesByName(name))using(p){if(p.MainWindowHandle!=IntPtr.Zero)return p.MainWindowHandle;}return IntPtr.Zero;
 }
 static void Front(IntPtr h){if(IsIconic(h))ShowWindowAsync(h,9);SetForegroundWindow(h);}
 static void Menu(List<KeyValuePair<string,Action>> items,Point? point=null){
  var menu=Popup();menu.ShowImageMargin=false;
  foreach(var item in items){var action=item.Value;var entry=menu.Items.Add(item.Key);entry.Enabled=action!=null;entry.Click+=delegate{try{action();}catch{}};}
  DisplayPopup(menu,point??Cursor.Position);
 }
 static void Add(List<KeyValuePair<string,Action>> m,string s,Action a){m.Add(new KeyValuePair<string,Action>(s,a));}
 [StructLayout(LayoutKind.Sequential)]struct Search{public int size,auth,remember,unknown,connected,inquiry;public byte timeout;public IntPtr radio;}
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Device{
  public int size;public ulong address;public uint cls;public int connected,remembered,auth;
  [MarshalAs(UnmanagedType.ByValArray,SizeConst=16)]public ushort[] times;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=248)]public string name;
 }
 [DllImport("bthprops.cpl")]static extern IntPtr BluetoothFindFirstDevice(ref Search search,ref Device d);
 [DllImport("bthprops.cpl")]static extern bool BluetoothFindNextDevice(IntPtr find,ref Device d);
 [DllImport("bthprops.cpl")]static extern bool BluetoothFindDeviceClose(IntPtr find);
 static Dictionary<string,bool> Devices(){
  var list=new Dictionary<string,bool>();
  var s=new Search{size=Marshal.SizeOf(typeof(Search)),auth=1,remember=1,connected=1};
  var d=new Device{size=Marshal.SizeOf(typeof(Device))};
  IntPtr f=BluetoothFindFirstDevice(ref s,ref d);
  if(f!=IntPtr.Zero)try{do{if(!String.IsNullOrEmpty(d.name))list[d.name]=d.connected!=0;}while(BluetoothFindNextDevice(f,ref d));}finally{BluetoothFindDeviceClose(f);}
  return list;
 }
 static void Bluetooth(Point p){
  var list=new List<KeyValuePair<string,Action>>();
  foreach(var q in Devices()){
    var name=q.Key;bool connected=q.Value;
    Add(list,(connected?Tr("Отключить · ","Disconnect · "):Tr("Подключить · ","Connect · "))+name,delegate{Process.Start("ms-settings:bluetooth");ThreadPool.QueueUserWorkItem(delegate{try{ToggleDevice(name,connected);}catch{}});});
  }
  Add(list,Tr("Все устройства Bluetooth ↗","All Bluetooth devices ↗"),delegate{Process.Start("ms-settings:bluetooth");});Menu(list,p);
 }
 static void ToggleDevice(string name,bool disconnect){
  for(int i=0;i<8;i++){
   Thread.Sleep(550);var h=GetForegroundWindow();uint pid;GetWindowThreadProcessId(h,out pid);
   using(var p=Process.GetProcessById((int)pid))if(p.ProcessName!="SystemSettings"&&p.ProcessName!="ApplicationFrameHost")continue;
   var root=A.FromHandle(h);
   var match=All(root,new PropertyCondition(A.NameProperty,name));
   if(match.Length!=1)continue;
   var item=match[0];
   for(int depth=0;depth<4&&item!=null;depth++){
    var box=item.Current.BoundingRectangle;
    if(box.Height>210||item.Current.ControlType==CT.Window)break;
    var candidates=All(item,Is(CT.Button));
    var direct=candidates.SingleOrDefault(c=>ActionName(c.Current.Name,disconnect));
    if(direct!=null && GetForegroundWindow()==h){Invoke(direct);return;}
    var more=candidates.SingleOrDefault(c=>c.Current.Name.StartsWith("Дополнительные параметры")||c.Current.Name.StartsWith("More options"));
    if(more!=null&&GetForegroundWindow()==h&&Invoke(more)){
     Thread.Sleep(400);
     if(GetForegroundWindow()!=h)return;
     var cmd=All(root,Is(CT.MenuItem)).SingleOrDefault(c=>ActionName(c.Current.Name,disconnect)&&!c.Current.IsOffscreen);
     if(cmd!=null)Invoke(cmd);return;
    }
    item=TreeWalker.ControlViewWalker.GetParent(item);
   }
  }
 }
 static bool ActionName(string n,bool off){return off?(n=="Отключить"||n=="Disconnect"||n=="Отсоединить"):(n=="Подключить"||n=="Connect");}
 static A[] WButtons(IntPtr hwnd){var root=A.FromHandle(hwnd);var c=new CacheRequest();c.Add(A.AutomationIdProperty);c.Add(A.NameProperty);c.Add(A.BoundingRectangleProperty);c.Add(A.IsOffscreenProperty);using(c.Activate())return All(root,Is(CT.Button));}
 static A FindMute(A[] buttons,string name){
   var col=buttons.SingleOrDefault(c=>c.Cached.AutomationId=="EditIconButton"&&
    (c.Cached.Name=="Отредактировать микс «Aux Mix»"||c.Cached.Name=="Edit mix “Aux Mix”"));
   var row=buttons.SingleOrDefault(c=>c.Cached.AutomationId=="ChannelButton"&&
    (c.Cached.Name=="Отредактировать канал «"+name+"»"||c.Cached.Name=="Edit channel “"+name+"”"));
   if(row==null||col==null)return null;
   var box=row.Cached.BoundingRectangle;var header=col.Cached.BoundingRectangle;
   if(box.IsEmpty||header.IsEmpty)return null;
   var other=buttons.Where(c=>c.Cached.AutomationId=="EditIconButton"&&c.Cached.Name.Contains("микс")).Select(c=>c.Cached.BoundingRectangle.X).Where(x=>x>header.X).DefaultIfEmpty(header.X+258).Min();
   return buttons.SingleOrDefault(c=>{
     var b=c.Cached.BoundingRectangle;
     return c.Cached.AutomationId==""&&new[]{"Заглушить","Включить звук","Отменить заглушение","Снять заглушение","Mute","Unmute"}.Contains(c.Cached.Name) && b.Width>25&&b.Width<40&&
      b.X>=header.X-5&&b.X<other-5&&Math.Abs((b.Y+b.Height/2)-(box.Y+box.Height/2))<=6;
   });
 }
 static void Wave(){
   var h=Find("Elgato.WaveLink");
   var list=new List<KeyValuePair<string,Action>>();
   if(h!=IntPtr.Zero)try{
    var buttons=WButtons(h);
    foreach(var input in new[]{"Браузер","Browser","Chrome","Microsoft Edge","Голосовой чат","Aux 1","Aux 2","Discord","Telegram","WhatsApp"}){
      var c=FindMute(buttons,input);if(c==null)continue;
      string before=c.Cached.Name;
      var label=(before=="Заглушить"||before=="Mute"?Tr("Выключить","Turn off"):Tr("Включить","Turn on"))+" · "+input;
      Add(list,label,delegate{
        var current=FindMute(WButtons(h),input);
        if(current!=null&&current.Cached.Name==before)Invoke(current);
      });
    }
   }catch{}
   if(list.Count==0)Add(list,Tr("Нет отдельных каналов в Aux Mix","No separate channels in Aux Mix"),null);
   if(h!=IntPtr.Zero)Add(list,Tr("Открыть Wave Link ↗","Open Wave Link ↗"),delegate{Front(h);});else Add(list,Tr("Запустите Wave Link и настройте Aux Mix","Open Wave Link and configure Aux Mix"),null);
   Menu(list);
 }
 [STAThread]static void Main(string[] args){
  SetProcessDpiAwarenessContext((IntPtr)(-4));SetDefaultDllDirectories(0x800);Application.EnableVisualStyles();
  if(args.Length==0)return; if(args[0]=="resume-yandex"){Environment.ExitCode=TryResumePlayer();return;}
  if(args.Length==2&&args[0]=="verify"){Environment.ExitCode=VerifyFile(args[1]);return;}
  if(args[0]=="check"){Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new System.Text.UTF8Encoding(false)){AutoFlush=true});
   Console.WriteLine("GPU "+Temp()+" C, paired "+Devices().Count);
   foreach(var scr in Screen.AllScreens){
    var r=scr.WorkingArea;var q=new Rectangle(r.Left+(r.Width-388)/2,r.Top+10,388,186);
    Console.WriteLine("Monitor "+r+" clean "+Choose(r,q,new List<Rectangle>())+" occupied "+Choose(r,q,new List<Rectangle>{q}));
   }
   try{var wh=Find("Elgato.WaveLink");if(wh==IntPtr.Zero)Console.WriteLine("No Wave Link window");else{var b=WButtons(wh);
    foreach(string input in new[]{"Браузер","Голосовой чат","Aux 1","Aux 2"})Console.WriteLine("found "+input+" "+(FindMute(b,input)!=null));}}catch(Exception ex){Console.WriteLine(ex.Message);}
   SelfCheck();return;
  }
  long nHost;if(!long.TryParse(args[0],out nHost)||!IsWindow((IntPtr)nHost))return;
  var helper=new IslandAssist((IntPtr)nHost);
  Application.Run();
  if(helper.tray!=null)helper.tray.Dispose();
  foreach(var hook in helper.hooks)UnhookWinEvent(hook);
  if(init)nvmlShutdown();
  helper.DestroyHandle();GC.KeepAlive(helper);
 }
}
