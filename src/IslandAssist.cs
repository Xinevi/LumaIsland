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
[assembly:System.Reflection.AssemblyVersion("1.0.7.0")]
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
 DateTime nextScan,earliestRescan;
 volatile int scanMs=1800;
 IntPtr observed;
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
  public readonly List<Rectangle> openBars=new List<Rectangle>();
  public void ReserveEdge(Rectangle edge){
   // The thin seam at the top of a title toolbar isn't a search box.
   int y=edge.Top+edge.Height/2;
   if(openBars.Any(r=>Math.Abs(r.Top-y)<=5&&r.Left<=edge.Left&&r.Right>=edge.Right))return;
   Reserve(edge);
  }
  public readonly HashSet<Rectangle> visual=new HashSet<Rectangle>();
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
 // Use actual geometry once the provider reports content. Retain the
 // caption buttons as a fallback but do not invent walls beside the pill.
 static void RevealCenter(Obstacles zones,Rectangle area,Rectangle original,Obstacles items){
  var band=zones.header;
  if(band.IsEmpty)return;
  if(items.Count>0||items.controls.Count>0){
   zones.chrome.Remove(band);zones.Remove(band);return;
  }
 }
 static int TopCenter(Rectangle area,Rectangle original,List<Rectangle> boxes){
  if(Math.Abs(original.Left+original.Width/2-(area.Left+area.Width/2))<=1&&
     original.Top>=area.Top&&original.Top<=area.Top+48&&SafeChoice(0,area,original,boxes))return 0;
  return SafeChoice(2,area,original,boxes)?2:-1;
 }
 static int Choose(Rectangle area,Rectangle original,List<Rectangle> boxes){
  int nearest=NearestFree(area,original,boxes);
  return nearest>=0?nearest:LeastOverlap(area,original,boxes);
 }
 // No fitting gap anywhere: keep the island reachable, prioritizing protected
 // controls and video. Bound work even on very dense document trees.
 static int LeastOverlap(Rectangle area,Rectangle original,List<Rectangle> boxes){
  var z=boxes as Obstacles;
  int maxX=area.Right-original.Width,maxY=area.Bottom-original.Height;
  if(maxX<area.Left||maxY<area.Top||area.Width>32767||area.Height>32767)return 2;
  var goal=Slot(area,original,2);
  var xs=new HashSet<int>{area.Left,goal.Left,maxX};
  var ys=new HashSet<int>{area.Top,Math.Min(goal.Top,maxY),maxY};
  var chrome=new HashSet<Rectangle>(z==null?new List<Rectangle>():z.chrome);
  var video=new HashSet<Rectangle>(z==null?new List<Rectangle>():z.video);
  var controls=new HashSet<Rectangle>(z==null?new List<Rectangle>():z.controls);
  var list=boxes.Where(r=>r.IntersectsWith(area)).Distinct().OrderBy(r=>r.Top).ToArray();
  foreach(var r in list){
   xs.Add(r.Left-original.Width);xs.Add(r.Right);
   ys.Add(r.Top-original.Height);ys.Add(r.Bottom);
  }
  int best=2,rank=int.MaxValue;double min=double.MaxValue;
  int budget=Math.Max(5,Math.Min(26,(int)Math.Sqrt(160000.0/Math.Max(1,list.Length))));
  var columns=xs.Where(x=>x>=area.Left&&x<=maxX).Take(3).Concat(xs.Where(x=>x>=area.Left&&x<=maxX).OrderBy(x=>Math.Abs(x-goal.Left)).Take(budget)).Distinct().ToArray();
  var rows=ys.Where(y=>y>=area.Top&&y<=maxY).Take(3).Concat(ys.Where(y=>y>=area.Top&&y<=maxY).OrderBy(y=>Math.Abs(y-goal.Top)).Take(budget)).Distinct();
  foreach(int y in rows)foreach(int x in columns){
   var q=new Rectangle(x,y,original.Width,original.Height);
   int hits=0;
   double score=Math.Sqrt(Math.Pow(x-goal.Left,2)+Math.Pow(y-goal.Top,2))*.02;
   foreach(var r in list){
    if(r.Top>=q.Bottom)break;
    if(!q.IntersectsWith(r))continue;
    int kind=video.Contains(r)?8:chrome.Contains(r)?4:controls.Contains(r)?1:0;
    hits|=kind;
    var a=Rectangle.Intersect(q,r);score+=(double)a.Width*a.Height*(kind==8?1000:kind+1);
    if(hits>rank||(hits==rank&&score>=min))break;
   }
   if(hits<rank||score<min){rank=hits;min=score;best=FreePoint|((y-area.Top)<<15)|(x-area.Left+original.Width/2);}
  }
  return best;
 }
 static List<Rectangle> Bounds(IntPtr h){return ReadBounds(h,false);}
 static bool VideoClass(string cls){
  if(String.IsNullOrEmpty(cls))return false;
  foreach(string part in cls.Split(' ')){
   string role=part.Split('_')[0];
   if(role=="html5-video-player"||role=="html5-video-container"||role=="html5-main-video"||
      role=="video-stream"||role=="ytd-reel-video-renderer"||role=="video-js"||role=="vjs-tech")return true;
   if(role=="videoWrapper"||role=="tileChild"||role=="streamVideo"||role=="pictureInPictureVideo")return true;
  }
  return false;
 }
 // Sample just outside the compact island. Require a persistent horizontal
 // edge on both sides so the overlay, glyphs and a blinking caret are not bars.
 static List<Rectangle> PanelEdges(Bitmap band,Rectangle bounds,Rectangle home,int gap){
  var edges=new List<Rectangle>();
  int left=home.Left-bounds.Left,right=home.Right-bounds.Left;
  int margin=Math.Min(left,bounds.Width-right);
  if(margin<48||band.Width!=bounds.Width||band.Height!=bounds.Height)return edges;
  int start=-1,last=-1;
  for(int y=2;y<band.Height-1;y++){
   int up=0,down=0;
   for(int side=0;side<2;side++){
    int brighter=0,darker=0;
    for(int i=0;i<7;i++){
     int dx=24+(margin-25)*i/6,x=side==0?left-1-dx:right+dx;
     Color a=band.GetPixel(x,y-2),b=band.GetPixel(x,y+1);
     int delta=(b.R-a.R)+2*(b.G-a.G)+(b.B-a.B);
     if(delta>=36)brighter++;else if(delta<=-36)darker++;
    }
    if(brighter>=5)up++;if(darker>=5)down++;
   }
   if(up==2||down==2){
    if(start<0)start=y;
    last=y;
   }else if(start>=0){
    int middle=bounds.Top+(start+last+1)/2;
    edges.Add(Rectangle.FromLTRB(bounds.Left,middle-gap,bounds.Right,middle+gap));
    start=-1;
   }
  }
  return edges;
 }
 // Inspect the current display in physical pixels. Sample several rows per
 // tile and combine adjacent busy tiles before the nearest-gap search.
 static List<Rectangle> VisualRegions(Bitmap frame,Rectangle display,Rectangle area,Rectangle mask,int tile){
  var list=new List<Rectangle>();
  int w=frame.Width,h=frame.Height;
  if(w!=display.Width||h!=display.Height||tile<8)return list;
  var row=new int[w];var count=new int[(w+tile-1)/tile];
  var pixels=frame.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
  try{
   for(int top=0;top<h;top+=tile){
    Array.Clear(count,0,count.Length);
    for(int y=top+1;y<Math.Min(h,top+tile);y+=4){
     int sy=display.Top+y;
     if(sy<area.Top||sy>=area.Bottom)continue;
     Marshal.Copy(IntPtr.Add(pixels.Scan0,y*pixels.Stride),row,0,w);
     bool skip=sy>=mask.Top&&sy<mask.Bottom;
     for(int x=3;x<w;x+=3){
      if(skip&&x>=mask.Left-display.Left&&x<mask.Right-display.Left+3)continue;
      int a=row[x],b=row[x-3];
      if(a==b)continue;
      if(Math.Abs((a&255)-(b&255))+Math.Abs(((a>>8)&255)-((b>>8)&255))+Math.Abs(((a>>16)&255)-((b>>16)&255))>=82)count[x/tile]++;
     }
    }
    for(int i=0;i<count.Length;i++){
     if(count[i]<3)continue;
     int left=i*tile;
     while(i+1<count.Length&&count[i+1]>=3)i++;
     var r=Rectangle.Intersect(area,new Rectangle(display.Left+left-4,display.Top+top-4,(i+1)*tile-left+8,tile+8));
     if(r.Width>0&&r.Height>0)list.Add(r);
    }
   }
  }finally{frame.UnlockBits(pixels);Array.Clear(row,0,w);}
  return list;
 }
 // Render surfaces often have no accessibility tree. Keep only repeatable
 // narrow strokes (glyphs, HUD outlines), never raw frames, between scans.
 static bool GameSurface(string cls,Rectangle win,Rectangle display,bool caption,bool web,bool desktop){
  if(web||desktop)return false;
  return cls=="UnityWndClass"||cls=="UnrealWindow"||cls=="Valve001"||
   cls.StartsWith("SDL_app")||cls.StartsWith("GLFW")||cls=="LWJGL"||
   (!caption&&win.Contains(display));
 }
 static bool InstalledGame(uint pid){
  try{
   using(var proc=Process.GetProcessById((int)pid)){
    string path=proc.MainModule.FileName;
    return path.IndexOf(@"\steamapps\common\",StringComparison.OrdinalIgnoreCase)>=0||
      path.IndexOf(@"\XboxGames\",StringComparison.OrdinalIgnoreCase)>=0;
   }
  }catch{return false;}
 }
 readonly HudHistory hud=new HudHistory();
 sealed class HudHistory {
  IntPtr source;
  Rectangle bounds,viewport;
  long last;
  ulong[] prev,older;
  public void Reset(){prev=older=null;}
  static int Light(int c){return ((c&255)+2*((c>>8)&255)+((c>>16)&255))>>2;}
  static bool Strokes(ulong bits){
   int rows=0,hits=0;
   while(bits!=0){
    int row=(int)(bits&255);bits>>=8;
    if(row==0)continue;
    rows++;
    while(row!=0){row&=row-1;hits++;}
   }
   return rows>=3&&hits>=6;
  }
  public List<Rectangle> Read(Bitmap frame,Rectangle display,Rectangle window,Rectangle mask,IntPtr handle,long now){
   if(handle!=source||display!=bounds||window!=viewport||now-last>6000)Reset();
   source=handle;bounds=display;viewport=window;last=now;
   int w=frame.Width,h=frame.Height,cols=(w+15)/16;
   var bits=new ulong[cols*((h+15)/16)];
   var row=new int[w];
   var data=frame.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
   try{
    for(int y=1;y<h;y+=2){
     int sy=display.Top+y;
     if(sy<window.Top||sy>=window.Bottom)continue;
     bool skip=sy>=mask.Top&&sy<mask.Bottom;
     Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,w);
     int start=Math.Max(4,window.Left-display.Left+4),end=Math.Min(w-4,window.Right-display.Left-4);
     for(int x=start;x<end;x+=2){
      if(skip&&x>=mask.Left-display.Left-4&&x<mask.Right-display.Left+4)continue;
      int c=Light(row[x]),a=c-Light(row[x-4]);
      if(Math.Abs(a)<54)continue;
      int b=c-Light(row[x+4]);
      if((a>0&&b>=54)||(a<0&&b<=-54))
       bits[y/16*cols+x/16]|=1UL<<((y%16/2)*8+x%16/2);
     }
    }
   }finally{frame.UnlockBits(data);Array.Clear(row,0,row.Length);}
   var result=new List<Rectangle>();
   if(older!=null){
    for(int i=0;i<bits.Length;i++){
     if(!Strokes(bits[i]&prev[i]&older[i]))continue;
     int first=i;
     while(i%cols<cols-1&&Strokes(bits[i+1]&prev[i+1]&older[i+1]))i++;
     result.Add(new Rectangle(display.Left+first%cols*16-6,display.Top+i/cols*16-6,(i-first+1)*16+12,28));
    }
   }
   older=prev;prev=bits;
   return result;
  }
 }

 void InspectMonitor(IntPtr game,Rectangle display,Rectangle area,Rectangle window,Rectangle home,Rectangle mask,Obstacles zones,double scale,bool browser,bool desktop){
  if(display.Width<=0||display.Height<=0||desktop)return; // shell icons are read via UIA, ignore wallpaper
  try{
   using(var frame=new Bitmap(display.Width,display.Height)){
    using(var g=Graphics.FromImage(frame))g.CopyFromScreen(display.Location,Point.Empty,display.Size);
    if(game!=IntPtr.Zero){
     var stable=hud.Read(frame,display,window,mask,game,placementClock.ElapsedMilliseconds);
     zones.visual.UnionWith(stable);zones.AddRange(stable);
     return;
    }
    if(browser){
     int edge=(int)Math.Round(96*scale);
     var region=Rectangle.Intersect(Rectangle.Intersect(window,area),new Rectangle(home.Left-edge,area.Top,home.Width+2*edge,Math.Min(400,(int)(218*scale))));
     if(region.Width>=home.Width+96&&region.Height>=48&&region.Width<=1600){
      var src=region;src.Offset(-display.Left,-display.Top);
      using(var band=frame.Clone(src,frame.PixelFormat))
       foreach(var r in PanelEdges(band,region,home,(int)Math.Ceiling(8*scale)))zones.ReserveEdge(r);
     }
    }
    var visual=VisualRegions(frame,display,area,mask,Math.Max(16,(int)Math.Round(16*scale)));
    zones.visual.UnionWith(visual);zones.AddRange(visual);
   }
  }catch(System.ComponentModel.Win32Exception){}catch(ArgumentException){}catch(ExternalException){}catch(OutOfMemoryException){}
 }
 // A toolbar's bounding box also covers empty space between its children.
 // Scrolled text can have stale bounds behind the toolbar. Only clip it
 // when a content viewport starts at its bottom; never clip real controls.
 static void ResolveToolbars(Obstacles zones,List<Rectangle> bars,List<Rectangle> groups,List<Rectangle> labels){
  var views=new List<Rectangle>();
  foreach(var bar in bars){
   if(!zones.controls.Any(r=>bar.Contains(r.Left+r.Width/2,r.Top+r.Height/2))){
    var solid=Rectangle.Inflate(bar,6,6);
    zones.Add(solid);zones.controls.Add(solid);continue;
   }
   foreach(var view in groups)
    if(Math.Abs(view.Top-bar.Bottom)<=2&&view.Left>=bar.Left-12&&view.Right<=bar.Right+12)
     {views.Add(view);zones.openBars.Add(bar);}
  }
  foreach(var label in labels){
   var r=label;
   foreach(var view in views){
    if(label.Left+6<view.Left||label.Right-6>view.Right||label.Top+6>=view.Top||label.Bottom-6<=view.Top)continue;
    r=Rectangle.FromLTRB(r.Left,Math.Max(r.Top,view.Top-6),r.Right,r.Bottom);
   }
   if(r.Height>0)zones.Add(r);
  }
 }
 static Obstacles ReadBounds(IntPtr h,bool discord){
  bool desktop=DesktopClass(WindowClass(h));
  if(desktop){
   var view=FindWindowEx(h,IntPtr.Zero,"SHELLDLL_DefView",null);
   var list=view==IntPtr.Zero?IntPtr.Zero:FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
   if(list!=IntPtr.Zero)h=list;
  }
  var rects=new Obstacles();
  var req=new CacheRequest();req.Add(A.BoundingRectangleProperty);req.Add(A.IsOffscreenProperty);req.Add(A.ControlTypeProperty);
  string cls=WindowClass(h);
  bool web=cls.StartsWith("Chrome_",StringComparison.Ordinal)||cls=="MozillaWindowClass";
  bool media=discord||web;
  var images=new List<Rectangle>();
  var bars=new List<Rectangle>();var labels=new List<Rectangle>();var groups=new List<Rectangle>();
  if(media)req.Add(A.ClassNameProperty);
  req.AutomationElementMode=AutomationElementMode.None;
  var root=A.FromHandle(h);
  using(req.Activate()){
   Condition filter=new OrCondition(Is(CT.Edit),Is(CT.Button),Is(CT.ComboBox),Is(CT.SplitButton),
     Is(CT.CheckBox),Is(CT.RadioButton),Is(CT.TabItem),Is(CT.MenuItem),Is(CT.Hyperlink),Is(CT.Slider),
     Is(CT.ProgressBar),Is(CT.Spinner),Is(CT.StatusBar),Is(CT.Text),Is(CT.Image),Is(CT.ListItem),Is(CT.TreeItem),Is(CT.HeaderItem),Is(CT.DataItem),Is(CT.Tab),Is(CT.ToolBar),Is(CT.Header));
   if(media)filter=new OrCondition(filter,Is(CT.Group),Is(CT.Image),Is(CT.Pane),Is(CT.Custom));
   if(desktop)filter=Is(CT.ListItem);
   foreach(A c in All(root,filter)){
    var b=c.Cached.BoundingRectangle;if(b.IsEmpty||c.Cached.IsOffscreen||b.Width<3||b.Height<3)continue;
    if(b.Width>65535||b.Height>65535)continue;
    // Some providers expose the entire document as a tab container.
    if((c.Cached.ControlType==CT.Tab||c.Cached.ControlType==CT.ToolBar||c.Cached.ControlType==CT.Header)&&b.Height>160)continue;
    var box=Rectangle.FromLTRB((int)Math.Floor(b.Left)-6,(int)Math.Floor(b.Top)-6,(int)Math.Ceiling(b.Right)+6,(int)Math.Ceiling(b.Bottom)+6);
    if(media){
     var type=c.Cached.ControlType;
     if(b.Width>=96&&b.Height>=54&&VideoClass(c.Cached.ClassName)){
      rects.ProtectVideo(box);continue;
     }
     if(type==CT.Group&&b.Width>=200&&b.Height>=100)groups.Add(Rectangle.Inflate(box,-6,-6));
     if(type==CT.Group||type==CT.Pane||type==CT.Custom)continue;
     if(web&&type==CT.ToolBar){bars.Add(Rectangle.Inflate(box,-6,-6));continue;}
     if(web&&type==CT.Text){labels.Add(box);continue;}
     if(web&&type==CT.Image&&b.Height>120){images.Add(box);continue;}
    }
    rects.Add(box);
    if(c.Cached.ControlType!=CT.Text&&c.Cached.ControlType!=CT.Image)rects.controls.Add(box);
   }
  }
  ResolveToolbars(rects,bars,groups,labels);
  // A blurred backdrop may extend past a video on all sides.
  // Do not reserve it as another video. The pixel pass still checks its margins.
  foreach(var image in images.Distinct()){
   if(rects.video.Any(v=>image.Contains(v)&&image.Width>v.Width*1.35&&image.Height>v.Height*1.1))continue;
   rects.Add(image);
  }
  return rects;
 }
 const string Pref=@"HKEY_CURRENT_USER\Software\LumaIsland\Positions";
 void Reply(int op,int n){PostMessage(host,Msg,(IntPtr)op,(IntPtr)n);}
 int fullW=380,fullH=184,compactW,compactH;
 IntPtr jobWindow,jobTarget;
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
 // Bit 30 marks an exact center-x/top-y pair relative to the monitor work area.
 const int FreePoint=0x40000000;
 static int NearestFree(Rectangle area,Rectangle original,List<Rectangle> boxes){
  if(original.Width>area.Width||original.Height>area.Height||area.Width>32767||area.Height>32767)return -1;
  var target=Slot(area,original,2);
  int xmax=area.Right-target.Width,ymax=area.Bottom-target.Height;
  var obstacles=boxes.Where(r=>r.Width>0&&r.Height>0&&r.IntersectsWith(area)).Distinct().OrderBy(r=>r.Left).ToArray();
  // At each obstacle edge, merge the forbidden x intervals. Between edges
  // the set of valid x coordinates is constant, so no pixel scan is needed.
  var edges=new HashSet<int>{area.Top,Math.Min(ymax,target.Top),ymax};
  foreach(var r in obstacles){edges.Add(r.Top-target.Height);edges.Add(r.Bottom);}
  long best=long.MaxValue;int result=-1;
  foreach(int y in edges.Where(v=>v>=area.Top&&v<=ymax).OrderBy(v=>Math.Abs(v-target.Top))){
   long dy=y-target.Top;
   if(dy*dy>best)break;
   Action<int,int> consider=(left,right)=>{
    if(left>right)return;
    int x=Math.Max(left,Math.Min(right,target.Left));
    long dx=x-target.Left,score=dx*dx+dy*dy;
    if(score>=best)return;
    best=score;
    result=FreePoint|((y-area.Top)<<15)|(x-area.Left+original.Width/2);
   };
   int from=area.Left;
   foreach(var r in obstacles){
    if(r.Top>=y+target.Height||r.Bottom<=y||r.Right<=from)continue;
    consider(from,Math.Min(xmax,r.Left-target.Width));
    from=r.Right;
    if(from>xmax)break;
   }
   consider(from,xmax);
  }
  return result;
 }
 static bool DesktopClass(string cls){return cls=="WorkerW"||cls=="Progman";}
 static string WindowClass(IntPtr h){
  var c=new System.Text.StringBuilder(128);GetClassName(h,c,c.Capacity);return c.ToString();
 }
 static bool BackgroundSurface(IntPtr h){
  var cls=WindowClass(h);
  if(cls=="CEF-OSC-WIDGET")return true;
  if(cls!="Windows.UI.Core.CoreWindow")return false;
  uint pid;GetWindowThreadProcessId(h,out pid);
  try{using(var proc=Process.GetProcessById((int)pid))return proc.ProcessName=="TextInputHost";}catch{return false;}
 }
 static Rectangle Slot(Rectangle area,Rectangle origin,int n){
  if(n>=FreePoint)return new Rectangle(area.Left+(n&32767)-origin.Width/2,area.Top+((n>>15)&32767),origin.Width,origin.Height);
  if(n==0)return origin;
  int i=n-1;
  return new Rectangle(i%3==0?area.Left+16:i%3==1?area.Left+(area.Width-origin.Width)/2:area.Right-origin.Width-16,
    i<3?area.Top+12:i<6?area.Bottom-origin.Height-12:area.Top+(area.Height-origin.Height)*(i<9?1:2)/3,origin.Width,origin.Height);
 }
 // When focus is on the other monitor, inspect the visible window under
 // the island instead of inspecting the full-screen game or resetting home.
 IntPtr UnderIsland(Rectangle area){
  IntPtr found=IntPtr.Zero,desktop=IntPtr.Zero;
  var home=Slot(area,Origin(),2);
  EnumWindows(delegate(IntPtr q,IntPtr unused){
   Box b;uint owner;int cloaked;
   if(q==host||!IsWindowVisible(q)||IsIconic(q)||!GetWindowRect(q,out b))return true;
   var r=Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
   if(r.Width<65||r.Height<30||!r.IntersectsWith(home))return true;
   GetWindowThreadProcessId(q,out owner);
   if(owner==hostPid||Overlay(q)||DwmGetWindowAttribute(q,14,out cloaked,4)!=0||cloaked!=0)return true;
   var cls=new System.Text.StringBuilder(96);GetClassName(q,cls,96);
   if(DesktopClass(cls.ToString())){
    if(FindWindowEx(q,IntPtr.Zero,"SHELLDLL_DefView",null)!=IntPtr.Zero)desktop=q;
    return true;
   }
   if(BackgroundSurface(q))return true;
   found=q;return false;
  },IntPtr.Zero);
  return found!=IntPtr.Zero?found:desktop;
 }
 IntPtr iconHost;Obstacles iconBounds;DateTime iconsExpire;volatile int iconEpoch;int cachedIcons;
 Obstacles DesktopBounds(IntPtr h){
  int rev=iconEpoch;
  if(iconBounds!=null&&iconHost==h&&cachedIcons==rev&&DateTime.UtcNow<iconsExpire)return iconBounds;
  var items=ReadBounds(h,false);
  iconHost=h;cachedIcons=rev;iconsExpire=DateTime.UtcNow.AddSeconds(8);iconBounds=items;return items;
 }
 void Watch(IntPtr hook,uint ev,IntPtr h,int id,int child,uint thread,uint tick){
  if(!ready||h==IntPtr.Zero||h==host)return;
  if(ev>=0x8000){
   if(h==iconHost||((ev==0x800B||ev==0x8002||ev==0x8003)&&id==-4&&WindowClass(h)=="SysListView32"))iconEpoch++;
   if(h==observed&&(ev==0x8001||ev==0x8003)&&id==0){
    generation++;earliestRescan=DateTime.MinValue;nextScan=DateTime.UtcNow;delay.Start();return;
   }
   if((ev==0x8002||ev==0x8003)&&id==0&&h!=observed&&!Overlay(h)){
    Box bounds;
    if(GetWindowRect(h,out bounds)&&Rectangle.FromLTRB(bounds.L,bounds.T,bounds.R,bounds.B).IntersectsWith(Origin()))delay.Start();
   }
  }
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
  var monitor=Screen.FromPoint(new Point(anchorX,anchorY));
  var display=monitor.Bounds;
  var area=monitor.WorkingArea;
  IntPtr fg=GetForegroundWindow(),h=fg;Box w;
  if(!GetWindowRect(h,out w))return;
  var intersection=Rectangle.Intersect(Rectangle.FromLTRB(w.L,w.T,w.R,w.B),area);
  if(!intersection.IntersectsWith(Slot(area,Origin(),2))||DesktopClass(WindowClass(h))||BackgroundSurface(h)){
   h=UnderIsland(area);
   if(h==IntPtr.Zero||!GetWindowRect(h,out w)){
    generation++;observed=IntPtr.Zero;
    if(!CursorInPill())AcceptLayout(new LayoutScan{area=area,origin=Slot(area,Origin(),2),boxes=new Obstacles(),proposed=2},IntPtr.Zero);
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
  var original=Slot(area,Origin(),2);
  bool desktop=DesktopClass(WindowClass(h));
  bool editor=name.Equals("Codex",StringComparison.OrdinalIgnoreCase)||name.Equals("ChatGPT",StringComparison.OrdinalIgnoreCase);
  double scale=Math.Max(1,GetDpiForWindow(h)/96.0);
  bool browser=WindowClass(h).StartsWith("Chrome_",StringComparison.Ordinal)||WindowClass(h)=="MozillaWindowClass";
  bool caption=(GetWindowLong(h,-16)&0xC00000)!=0;
  bool game=GameSurface(WindowClass(h),win,display,caption,browser,desktop)||(!browser&&!desktop&&InstalledGame(pid));
  var blockers=desktop||game?new Obstacles():WindowZones(win,area,scale,caption,editor);
  if(game&&caption)blockers.Reserve(new Rectangle(win.Left,win.Top,win.Width,(int)(34*scale)));
  // Never jump to a guessed corner while waiting for the accessibility tree.
  if(busy){pending=1;return;}
  int epoch=++generation;
  if(h==slowH&&DateTime.UtcNow<retry)return;
  if(CursorInPill())return;
  busy=true;jobWindow=fg;jobTarget=h;jobState=0;
  nextScan=DateTime.UtcNow.AddMilliseconds(scanMs);
  ThreadPool.QueueUserWorkItem(delegate{
   int result=Math.Max(0,measured);var cost=Stopwatch.StartNew();
   try{
    Rectangle mask=Rectangle.Inflate(Slot(area,original,measured<0?2:measured),6,6);
    // Owned palettes and small topmost windows can obscure either candidate.
    EnumWindows(delegate(IntPtr q,IntPtr unused){
      Box b;uint owner;GetWindowThreadProcessId(q,out owner);int cloaked;
      if(owner==hostPid&&q!=host&&IsWindowVisible(q)&&WindowClass(q)=="DynamicIslandBackdrop"&&GetWindowRect(q,out b))
       mask=Rectangle.Inflate(Rectangle.FromLTRB(b.L,b.T,b.R,b.B),8,8);
      if(q!=h&&q!=host&&owner!=hostPid&&IsWindowVisible(q)&&!IsIconic(q)&&
         (q==fg||GetWindow(q,4)==h||(GetWindowLong(q,-20)&8)!=0)&&
         DwmGetWindowAttribute(q,14,out cloaked,4)==0&&cloaked==0&&GetWindowRect(q,out b)&&!Overlay(q)&&!BackgroundSurface(q)){
         var r=Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
         if(r.Width>=24&&r.Height>=16&&r.Width*r.Height<area.Width*area.Height*.7&&area.IntersectsWith(r))blockers.Reserve(Rectangle.Inflate(r,4,4));
      }
      return true;
    },IntPtr.Zero);
    {
     Obstacles items;
     try{items=desktop?DesktopBounds(h):ReadBounds(h,name.StartsWith("Discord",StringComparison.OrdinalIgnoreCase));}
     catch{if(!game)throw;items=new Obstacles();}
     if(browser&&epoch==generation)items=webHistory.Filter(h,win,items,placementClock.ElapsedMilliseconds);
     if(desktop)preferred=0;
     RevealCenter(blockers,area,original,items);
     if(editor)blockers.openBars.AddRange(items.openBars);
     if(!game)hud.Reset();
     InspectMonitor(game?h:IntPtr.Zero,display,area,win,original,mask,blockers,scale,browser,desktop);
     blockers.video.AddRange(items.video);
     blockers.AddRange(items);blockers.controls.AddRange(items.controls);
    }
    scanMs=(int)Math.Max(1200,Math.Min(4800,cost.ElapsedMilliseconds*9));
    if(!desktop&&cost.ElapsedMilliseconds>900){slowH=h;retry=DateTime.UtcNow.AddSeconds(browser?4:20);}
    int center=TopCenter(area,original,blockers);
    if(center>=0)result=2;
    else {
     int nearest=NearestFree(area,original,blockers);
     if(nearest>=0){
      result=nearest;
      var exact=Slot(area,original,nearest);
      // A remembered or AI choice cannot turn a small nudge into a distant jump.
      var target=Slot(area,original,2);
      Func<Rectangle,double> distance=r=>Math.Pow(r.Left-target.Left,2)+Math.Pow(r.Top-target.Top,2);
      if(preferred>0&&SafeChoice(preferred,area,original,blockers)&&distance(Slot(area,original,preferred))<=distance(exact)+16)
       result=preferred;
      if(exact.Top<=target.Top+4&&Math.Abs(exact.Left-target.Left)<=target.Width/2)result=nearest;
      else if(!game&&epoch==generation&&fg==GetForegroundWindow())
       result=Suggest(area,original,blockers,result,!desktop&&(h==fg||imageMode==2)?h:IntPtr.Zero,epoch,display);
     }else result=LeastOverlap(area,original,blockers);
    }
   }catch{
    // An unavailable UI tree is not evidence that the home position is clear.
    scanMs=2500;busy=false;PostMessage(Handle,Msg,(IntPtr)12,IntPtr.Zero);return;
   }
   earliestRescan=DateTime.UtcNow.AddMilliseconds(Math.Max(520,Math.Min(1600,cost.ElapsedMilliseconds*6)));
   if(epoch==generation&&GetForegroundWindow()==fg&&observed==h){
    completed=new LayoutScan{epoch=epoch,area=area,origin=original,boxes=blockers,proposed=result,state=jobState};
    PostMessage(Handle,Msg,(IntPtr)11,(IntPtr)epoch);
   }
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

 // Chromium briefly drops the whole accessibility tree or just its video
 // subtree during redraws. Missing data must not create a new empty lane.
 readonly BrowserHistory webHistory=new BrowserHistory();
 sealed class BrowserHistory {
  IntPtr source;
  Rectangle bounds;
  Obstacles good;
  long sampled,videoSeen;
  Rectangle[] lastVideo=new Rectangle[0];
  int misses;
  public Obstacles Filter(IntPtr h,Rectangle win,Obstacles items,long now){
   if(source!=h||win!=bounds){
    good=null;lastVideo=new Rectangle[0];source=h;bounds=win;misses=0;
   }
   if(good!=null&&items.Count==0&&now-sampled<5500)return good;
   if(items.Count>0){good=items;sampled=now;}
   if(items.video.Count>0){
    lastVideo=items.video.ToArray();videoSeen=now;misses=0;
   }else if(lastVideo.Length>0){
    ++misses;
    if(now-videoSeen<6000&&(misses<2||now-videoSeen<1600)){
     foreach(var r in lastVideo)items.ProtectVideo(r);
    }else lastVideo=new Rectangle[0];
   }
   return items;
  }
 }
 // Only the UI thread accepts a scan. A stale scan or a late cloud reply
 // cannot advance the confirmation timer for the next window.
 sealed class LayoutScan {
  public int epoch,proposed,state;
  public Rectangle area,origin;
  public Obstacles boxes;
 }
 volatile LayoutScan completed;
 readonly PositionLatch latch=new PositionLatch();
 sealed class PositionLatch {
  Rectangle screen;
  IntPtr window;
  int waiting;
  long since,lastMove,lastSample;
  public bool Pending {get{return waiting!=0;}}
  static int Risk(Rectangle r,Obstacles z){
   if(z.video.Any(r.IntersectsWith))return 4;
   if(z.controls.Any(r.IntersectsWith))return 3;
   if(z.chrome.Any(r.IntersectsWith))return 2;
   return z.Any(r.IntersectsWith)?1:0;
  }
  static long Overlap(Rectangle r,Obstacles z){
   long sum=0;
   foreach(var b in z){var a=Rectangle.Intersect(b,r);sum+=(long)a.Width*a.Height;}
   return sum;
  }
  int Move(int to,long now){
   waiting=0;lastMove=now;return to;
  }
  public int Resolve(int current,int proposed,Rectangle area,Rectangle home,Obstacles z,IntPtr target,long now){
   bool changed=area!=screen;
   if(changed||target!=window||now-lastSample>6500)waiting=0;
   screen=area;window=target;lastSample=now;
   if(changed||current<0)return Move(proposed,now);
   var here=Slot(area,home,current);
   var there=Slot(area,home,proposed);
   if(!area.Contains(here))return Move(proposed,now);
   if(here==there){waiting=0;return current;}
   int risk=Risk(here,z),next=Risk(there,z);
   // A free spot is sticky. Only a confirmed return to top center can
   // displace it, regardless of how much closer another candidate is.
   bool nearHome=there.Top<=home.Top+4&&Math.Abs(there.Left-home.Left)<=home.Width/2;
   bool alreadyNear=here.Top<=home.Top+4&&Math.Abs(here.Left-home.Left)<=home.Width/2;
   if(risk==0&&(next!=0||!(proposed==2||(nearHome&&!alreadyNear)))){waiting=0;return current;}
   if(next>risk){waiting=0;return current;}
   if(next==risk&&next!=0){
    // With no clear gap, require a material reduction in occlusion.
    long oldArea=Overlap(here,z),newArea=Overlap(there,z);
    if(oldArea-newArea<Math.Max(100,oldArea/4)){waiting=0;return current;}
   }
   // Keep buttons, fields and video usable immediately. Pixel noise, text
   // animations and brief gaps in UI Automation require a second sample.
   if((risk>=3&&next==0)||(risk==4&&next<4))return Move(proposed,now);
   int reason=risk==0?1:next==0?2:3;
   if(waiting!=reason){waiting=reason;since=now;return current;}
   long confirm=reason==1?1350:reason==2?450:1400;
   long settle=reason==1?2400:reason==2?700:2400;
   if(now-since<confirm||now-lastMove<settle)return current;
   return Move(proposed,now);
  }
 }
 static readonly Stopwatch placementClock=Stopwatch.StartNew();
 void AcceptLayout(LayoutScan scan,IntPtr target){
  int choice=latch.Resolve(measured,scan.proposed,scan.area,scan.origin,scan.boxes,target,placementClock.ElapsedMilliseconds);
  if(latch.Pending){
   DateTime follow=DateTime.UtcNow.AddMilliseconds(700);
   if(nextScan>follow)nextScan=follow;
  }
  if(measured!=choice){Reply(2,choice);measured=choice;}
  State(choice!=scan.proposed&&scan.state==3?2:scan.state);
 }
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
    case 11:{
     var scan=completed;
     if(scan!=null&&v==generation&&scan.epoch==v&&jobWindow==GetForegroundWindow()&&jobTarget==observed){
      completed=null;
      if(!CursorInPill())AcceptLayout(scan,observed);else delay.Start();
     }
     break;
    }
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
   if(ready&&!closing&&observed!=IntPtr.Zero&&(!IsWindowVisible(observed)||IsIconic(observed)))nextScan=DateTime.UtcNow;
   if(ready&&!closing&&DateTime.UtcNow>=nextScan){
    nextScan=DateTime.UtcNow.AddMilliseconds(scanMs);Check();
   }
  };
  onEvent=Watch;
  foreach(uint ev in new uint[]{3,11,0x8005,0x800B,0x12,0x8001,0x8002,0x8003,0x8004,0x0115})hooks.Add(SetWinEventHook(ev,ev,IntPtr.Zero,onEvent,0,0,2));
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
