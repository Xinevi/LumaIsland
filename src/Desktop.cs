using System;
using Accessibility;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using Microsoft.Win32;

sealed partial class IslandAssist {
 const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
 const string Base=@"Software\LumaIsland";
 NotifyIcon tray;
 Form form;
 int reading;
 DateTime nextRead;
 // MSI Afterburner SDK, MAHM v2. The optional shared view is read only while
 // the system card is visible. Reject stale samples and non-CPU channels.
 static int AfterburnerCpu(){
  try{
   using(var map=MemoryMappedFile.OpenExisting("MAHMSharedMemory",MemoryMappedFileRights.Read))
   using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
    if(view.Capacity<32||view.ReadUInt32(0)!=0x4D41484D||view.ReadUInt32(4)>>16!=2)return -1;
    long head=view.ReadUInt32(8),count=view.ReadUInt32(12),stride=view.ReadUInt32(16);
    long sample=view.ReadUInt32(20);
    if(head<32||count>4096||stride<1324||head+count*stride>view.Capacity||
       Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-sample)>15)return -1;
    for(long i=0; i<count; ++i){
     long off=head+i*stride;
     if(view.ReadUInt32(off+1320)!=0x80)continue;
     var name=new byte[260];view.ReadArray(off,name,0,name.Length);
     string channel=System.Text.Encoding.ASCII.GetString(name).Split('\0')[0];
     if(!channel.Equals("CPU temperature",StringComparison.OrdinalIgnoreCase)&&!channel.Equals("CPU package temperature",StringComparison.OrdinalIgnoreCase)&&!channel.Equals("CPU Package",StringComparison.OrdinalIgnoreCase))continue;
     var unit=new byte[8];view.ReadArray(off+260,unit,0,unit.Length);
     string symbol=System.Text.Encoding.ASCII.GetString(unit).Split('\0')[0];
     float temp=view.ReadSingle(off+1300);
     if(symbol.EndsWith("F",StringComparison.Ordinal))temp=(temp-32)*5/9;
     else if(!symbol.EndsWith("C",StringComparison.Ordinal))continue;
     if(temp>0&&temp<130&&view.ReadUInt32(20)==sample&&view.ReadUInt32(0)==0x4D41484D)
      return (int)Math.Round(temp);
    }
   }
  }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(System.Security.SecurityException){}
  return -1;
 }
 // Core Temp SDK, common prefix of CoreTempSharedData and CoreTempSharedDataEx.
 static int ReadCoreTemps(MemoryMappedViewAccessor v){
  if(v.Capacity<2686)return -1;
  long cores=v.ReadUInt32(1536),cpus=v.ReadUInt32(1540);
  int fahrenheit=v.ReadByte(2684),delta=v.ReadByte(2685);
  if(cores<1||cores>256||cpus<1||cpus>128||cores*cpus>256||fahrenheit>1||delta>1)return -1;
  double hottest=-1;
  for(long i=0;i<cores*cpus;i++){
   double value=v.ReadSingle(1544+4*i);
   if(fahrenheit!=0)value=(value-(delta==0?32:0))*5/9;
   if(delta!=0){
    long max=v.ReadUInt32(1024+4*(i/cores));
    if(max<50||max>130||value<0)continue;
    value=max-value;
   }
   if(value>0&&value<=130)hottest=Math.Max(hottest,value);
  }
  return (int)Math.Round(hottest);
 }
 static int CoreTempCpu(){
  foreach(string key in new[]{"CoreTempMappingObjectEx","CoreTempMappingObject"}){
   try{
    using(var m=MemoryMappedFile.OpenExisting(key,MemoryMappedFileRights.Read))
    using(var v=m.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
     int result=ReadCoreTemps(v);if(result>0)return result;
    }
   }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(System.Security.SecurityException){}
  }
  return -1;
 }
 static int CpuChannel(string id,string name){
  if(!id.ToLowerInvariant().Contains("cpu"))return 0;
  string n=name.Trim().ToLowerInvariant();
  if(n=="cpu package"||n=="cpu die (average)"||n=="tdie"||n.Contains("tctl/tdie"))return 3;
  if(n=="core max"||n=="cpu core max"||n=="cpu cores"||n=="cpu core"||n=="core (tdie)")return 2;
  return System.Text.RegularExpressions.Regex.IsMatch(n,@"^(?:cpu )?(?:[pe]-)?core\s*#?\d+(?:\s*\(.*\))?$")?1:0;
 }
 static int CpuTemp(){
  int direct=AfterburnerCpu();if(direct>=0)return direct;
  direct=CoreTempCpu();if(direct>0)return direct;
  foreach(var ns in new[]{@"root\LibreHardwareMonitor",@"root\OpenHardwareMonitor"}){
   try{
    int rank=0;double hottest=-1;
    using(var q=new ManagementObjectSearcher(ns,"SELECT Identifier,Name,Value FROM Sensor WHERE SensorType='Temperature'"))
    using(var items=q.Get()){
     foreach(ManagementObject row in items)using(row){
      int score=CpuChannel(row["Identifier"]+"",row["Name"]+"");
      if(score==0||score<rank||row["Value"]==null)continue;
      double x=Convert.ToDouble(row["Value"]);
      if(x>0&&x<=130){hottest=score>rank?x:Math.Max(hottest,x);rank=score;}
     }
    }
    if(rank>0)return (int)Math.Round(hottest);
   }catch{}
  }
  return -1;
 }
 void ReadTemps(){
  if(DateTime.UtcNow<nextRead||Interlocked.CompareExchange(ref reading,1,0)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
    try{Reply(1,Temp());int t=CpuTemp();Reply(6,t);nextRead=DateTime.UtcNow.AddSeconds(t<0?10:2);}
    finally{Interlocked.Exchange(ref reading,0);}
  });
 }
 void Note(string msg){tray.ShowBalloonTip(6000,"Luma Island",msg,ToolTipIcon.Info);}
 volatile int playerRequest;
 static readonly bool tracePlayer=Environment.GetEnvironmentVariable("LUMA_PLAYER_TRACE")=="1";
 static void PlayerTrace(string stage){
  if(!tracePlayer)return;
  try{File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaIsland","playback.log"),DateTime.UtcNow.ToString("HH:mm:ss")+" "+stage+Environment.NewLine);}catch{}
 }
 [System.Runtime.InteropServices.DllImport("oleacc.dll")]
 static extern int AccessibleObjectFromWindow(IntPtr h,uint id,ref Guid g,
    [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)]out IAccessible o);
 [System.Runtime.InteropServices.DllImport("oleacc.dll")]
 static extern int AccessibleChildren(IAccessible a,int start,int n,
    [System.Runtime.InteropServices.Out,System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPArray,SizeParamIndex=2)]object[] children,out int got);

 // Only the restored transport group, never "play" on a recommendation card.
 static IAccessible ResumeButton(IAccessible a,int depth,bool player,ref int budget){
  if(depth>30 || --budget<0)return null;
  try{
   int role=Convert.ToInt32(a.get_accRole(0));
   if(role==43){
    if(player){
     var label=a.get_accName(0);
     if((label=="Воспроизведение"||label=="Воспроизвести"||label=="Play") &&
        (Convert.ToInt32(a.get_accState(0)) & 0x8001)==0)return a;
    }
    return null;
   }
   if(role==20||role==16){
    var title=a.get_accName(0);
    player=player||title=="Плеер"||title=="Player";
   }
   int count=Math.Min(a.accChildCount,160),got;
   if(count<=0)return null;
   var nodes=new object[count];
   if(AccessibleChildren(a,0,count,nodes,out got)<0)return null;
   for(int i=got-1;i>=0&&budget>0;--i){
    var child=nodes[i] as IAccessible;
    if(child==null)continue;
    var result=ResumeButton(child,depth+1,player,ref budget);
    if(result!=null)return result;
   }
  }catch{}
  return null;
 }
 // Electron may report an untitled popup as MainWindowHandle instead of its player.
 [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
 static extern int GetWindowTextLength(IntPtr hwnd);
 static List<IntPtr> YandexWindows(){
  var ids=new HashSet<uint>();
  foreach(var proc in Process.GetProcessesByName("Яндекс Музыка"))using(proc){ids.Add((uint)proc.Id);}
  var windows=new List<IntPtr>();
  if(ids.Count!=0)EnumWindows(delegate(IntPtr h,IntPtr unused){
   uint owner;GetWindowThreadProcessId(h,out owner);
   if(ids.Contains(owner)&&IsWindowVisible(h)&&GetWindowTextLength(h)>0)windows.Add(h);
   return true;
  },IntPtr.Zero);
  return windows;
 }
 [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
 static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string type,string title);
 static IAccessible TransportPlay(IntPtr h){
  var iid=typeof(IAccessible).GUID;
  IAccessible root;
  if(h==IntPtr.Zero || AccessibleObjectFromWindow(h,0xfffffffc,ref iid,out root)!=0 || root==null)return null;
  int budget=1600;
  return ResumeButton(root,0,false,ref budget);
 }
 // Electron may replace its accessibility tree during startup. Keep each query
 // in a short-lived process so a stalled COM call cannot block the tray.
 static int TryResumePlayer(){
  var timer=Stopwatch.StartNew();
  try{
   foreach(var h in YandexWindows()){
    if(IsIconic(h))ShowWindowAsync(h,9);
    var renderer=FindWindowEx(h,IntPtr.Zero,"Chrome_RenderWidgetHostHWND",null);
    var play=TransportPlay(renderer)??TransportPlay(h);
    if(play==null)continue;
    var label=play.get_accName(0);
    if(label!="Воспроизведение"&&label!="Воспроизвести"&&label!="Play")continue;
    if(timer.ElapsedMilliseconds>4000)return 2;
    play.accDoDefaultAction(0);
    return 0;
   }
  }catch(Exception ex){PlayerTrace(ex.GetType().Name);}
  return 1;
 }
 void ResumeYandex(int request){
  if(request<=0||playerRequest!=request)return;
  ThreadPool.QueueUserWorkItem(delegate{
   var timer=Stopwatch.StartNew();
   int attempts=0;PlayerTrace("started");
   try{
    for(int i=0;i<15 && attempts<3;i++){
     Thread.Sleep(i==0?6000:2100);
     if(closing||request!=playerRequest||timer.ElapsedMilliseconds>=40500)return;
     PlayerTrace("checking");var windows=YandexWindows();
     if(windows.Count==0){PlayerTrace("loading");continue;}
     if(i==0 && IsIconic(windows[0])){
      ShowWindowAsync(windows[0],9);Thread.Sleep(500);
     }
     PlayerTrace("probe");using(var check=Process.Start(new ProcessStartInfo(typeof(IslandAssist).Assembly.Location,"resume-yandex"){UseShellExecute=false,CreateNoWindow=true})){
      long deadline=Math.Min(42500,timer.ElapsedMilliseconds+5000);
      while(!check.WaitForExit(100)){
       if(closing||request!=playerRequest||timer.ElapsedMilliseconds>=deadline){
        if(!check.HasExited)check.Kill();
        PlayerTrace("cancelled");break;
       }
      }
      if(check.HasExited)PlayerTrace("result "+check.ExitCode);if(check.HasExited && check.ExitCode==0){attempts++;PlayerTrace("play");Thread.Sleep(2000);}
     }
    }
   }catch(Exception ex){PlayerTrace(ex.GetType().Name);}
  });
 }

 static string AppExe(int app){
  return app==1?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Spotify\Spotify.exe"):
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\YandexMusic\Яндекс Музыка.exe");
 }
 static string PlayerId(int app){return app==1?"SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify":"ru.yandex.desktop.music";}
 static bool InstalledPlayer(string file,string id){
  if(File.Exists(file))return true;
  dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
  dynamic folder=shell.NameSpace("shell:AppsFolder");
  return folder!=null&&folder.ParseName(id)!=null;
 }
 DateTime playerCheck;
 int installMask,checkingApps;
 void QueryPlayers(){
  if(Interlocked.Exchange(ref checkingApps,1)!=0)return;
  ThreadPool.QueueUserWorkItem(delegate{
   try{
    int open=(Find("Spotify")!=IntPtr.Zero?2:0)|(YandexWindows().Count!=0?4:0);
    if(DateTime.UtcNow>=playerCheck){
     int flags=128;
     for(int i=1;i<=2;++i)if(InstalledPlayer(AppExe(i),PlayerId(i)))flags|=1<<(4+i);
     installMask=flags;playerCheck=DateTime.UtcNow.AddSeconds(20);
    }
    if(!closing)Reply(30,open|installMask);
   }catch{playerCheck=DateTime.MinValue;}
   finally{Interlocked.Exchange(ref checkingApps,0);}
  });
 }
 void Launch(int app,int request){
  playerRequest=request;
  try{
   string exe=AppExe(app);
   var h=app==1?Find("Spotify"):YandexWindows().FirstOrDefault();
   if(h!=IntPtr.Zero)Front(h);
   else if(File.Exists(exe))Process.Start(exe,app==2?"--force-renderer-accessibility":"");
   else{
    string id=PlayerId(app);
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
    dynamic folder=shell.NameSpace("shell:AppsFolder");
    if(folder==null||folder.ParseName(id)==null){playerCheck=DateTime.MinValue;QueryPlayers();Note(Tr("Приложение не установлено.","App not installed."));return;}
    Process.Start("explorer.exe",@"shell:AppsFolder\"+id);
   }
   if(app==2)ResumeYandex(request);
   Reply(24,(request<<2)|app);
  }catch{Note(Tr("Не удалось запустить плеер. Откройте его вручную.","Could not start the player. Open it manually."));}
 }
 void OpenKde(){
  foreach(string folder in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs")}){
   string exe=Path.Combine(folder,@"KDE Connect\bin\kdeconnect-app.exe");
   if(File.Exists(exe)){try{Process.Start(exe);return;}catch{}}
  }
  Note(Tr("Нужен KDE Connect x64 на ПК и телефоне. В одной сети Wi-Fi примите запрос сопряжения и разрешите передачу заряда.","Install KDE Connect x64 on your PC and KDE Connect on your phone. Pair on the same Wi-Fi network and allow battery sharing."));
 }
 void SettingsForm(){
  if(form!=null&&!form.IsDisposed){form.Activate();return;}
  var f=form=new Form{Text=Tr("Luma Island   ·   Параметры","Luma Island   ·   Settings"),Font=MenuFont,Size=new Size(720,650),
   BackColor=CanvasInk,ForeColor=MainInk,Icon=tray.Icon,Padding=new Padding(18,10,18,12),
   MinimumSize=new Size(555,430),StartPosition=FormStartPosition.CenterScreen,AutoScaleMode=AutoScaleMode.Dpi};
  f.HandleCreated+=delegate{DarkFrame(f.Handle);};
  var g=new DataGridView{Dock=DockStyle.Fill,ReadOnly=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
   RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=PanelInk,
   BorderStyle=BorderStyle.None,GridColor=EdgeInk,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
   ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,EnableHeadersVisualStyles=false,MultiSelect=false,
   SelectionMode=DataGridViewSelectionMode.FullRowSelect,ShowCellToolTips=false};
  g.DefaultCellStyle=new DataGridViewCellStyle{BackColor=PanelInk,ForeColor=MainInk,SelectionBackColor=Color.FromArgb(49,65,82),SelectionForeColor=MainInk,Padding=new Padding(10,2,6,2)};
  g.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=EdgeInk,ForeColor=MutedInk,SelectionBackColor=EdgeInk,SelectionForeColor=MainInk,Padding=new Padding(10,3,6,3)};
  g.ColumnHeadersHeight=36;g.RowTemplate.Height=34;
  g.HandleCreated+=delegate{foreach(Control c in g.Controls)if(c is ScrollBar)SetWindowTheme(c.Handle,"DarkMode_Explorer",null);};
  g.EditingControlShowing+=delegate(object sender,DataGridViewEditingControlShowingEventArgs ev){
   ev.CellStyle.BackColor=CanvasInk;ev.CellStyle.ForeColor=MainInk;ev.Control.BackColor=CanvasInk;ev.Control.ForeColor=MainInk;
  };
  g.Columns.Add("name",Tr("Параметр","Setting"));g.Columns[0].ReadOnly=true;g.Columns[0].FillWeight=170;
  g.Columns.Add("val",Tr("Значение","Value"));
  string sub=Base+@"\Settings";
  using(var key=Registry.CurrentUser.OpenSubKey(sub)){
   foreach(var name in key.GetValueNames().Where(n=>!n.StartsWith("Modules.Transfer",StringComparison.OrdinalIgnoreCase) && n!="Modules.WeatherCity" && n!="Modules.Language" && n!="Modules.ClockFormat" && n!="Modules.QuickLookup" && !n.StartsWith("Shortcuts.Lookup",StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x)){var value=key.GetValue(name);var r=g.Rows[g.Rows.Add(Ru&&Names.ContainsKey(name)?Names[name]:System.Text.RegularExpressions.Regex.Replace(name.Replace("."," · "),"(?<=[a-z])(?=[A-Z])"," "),value.ToString())];r.Tag=value;r.Cells[0].ToolTipText=name;}
  }
  var searchBox=new Panel{Dock=DockStyle.Top,Height=48,Padding=new Padding(12,10,12,8),BackColor=PanelInk};
  var search=new TextBox{Dock=DockStyle.Fill,BackColor=PanelInk,ForeColor=MainInk,BorderStyle=BorderStyle.None,AccessibleName=Tr("Поиск по параметрам","Search settings")};
  searchBox.Controls.Add(search);
  searchBox.Controls.Add(new Label{Text=Tr("Поиск","Search"),ForeColor=AccentInk,Dock=DockStyle.Left,Width=67});
  searchBox.Click+=delegate{search.Focus();};
  search.TextChanged+=delegate{g.CurrentCell=null;foreach(DataGridViewRow row in g.Rows)row.Visible=(row.Cells[0].Value.ToString()+row.Cells[0].ToolTipText).IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0;};
  var guide=new Label{Dock=DockStyle.Top,Height=56,ForeColor=MutedInk,Text=Tr("1 — включить, 0 — выключить\r\nГород выбирается на странице «Настройки».","1 enables a feature, 0 disables it.\r\nChoose a city or use IP in Settings → City.")};
  var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=54,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,10,0,0)};
  var save=new Button{Text=Tr("Сохранить","Save"),BackColor=AccentInk,ForeColor=CanvasInk};
  var widgets=new Button{Text=Tr("Виджеты и главная","Widgets and home"),BackColor=EdgeInk,ForeColor=MainInk};
  foreach(var b in new[]{save,widgets}){
   b.AutoSize=true;b.Padding=new Padding(12,4,12,4);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;b.Cursor=Cursors.Hand;
  }
  widgets.Click+=delegate{ShowSection(1);};
  save.Click+=delegate{
   g.EndEdit();
   var changes=new Dictionary<string,object>();
   foreach(DataGridViewRow row in g.Rows){
    string name=row.Cells[0].ToolTipText,v=Convert.ToString(row.Cells[1].Value);int n;
    if(row.Tag.ToString()==v)continue;
    if(v.Length>1024||(row.Tag is int&&!int.TryParse(v,out n))){
     search.Clear();g.CurrentCell=row.Cells[1];guide.ForeColor=Color.FromArgb(255,171,138);
     guide.Text=Tr("Проверьте параметр «","Check setting “")+row.Cells[0].Value+"».\r\n"+(row.Tag is int?Tr("Введите целое число.","Enter an integer."):Tr("Максимум 1024 символа.","1024 characters maximum."));return;
    }
    changes[name]=row.Tag is int?(object)int.Parse(v):v;
   }
   using(var key=Registry.CurrentUser.CreateSubKey(sub))foreach(var edit in changes)key.SetValue(edit.Key,edit.Value);
   Reply(7,0);f.Close();
  };
  bar.Controls.Add(save);bar.Controls.Add(widgets);
  f.Controls.AddRange(new Control[]{g,searchBox,guide,bar});f.Show();search.Focus();
 }
 static void SelfCheck(){
  int count=0;
  foreach(var screen in new[]{new Rectangle(0,0,1366,728),new Rectangle(-1280,-55,1280,984),new Rectangle(1920,0,2560,1400),new Rectangle(0,-2160,3840,2120)})
   foreach(double z in new[]{1,1.25,1.5,2}){
    var q=new Rectangle(screen.Left+(screen.Width-(int)(380*z))/2,screen.Top+10,(int)(380*z),(int)(184*z));
    if(Choose(screen,q,new List<Rectangle>())!=0)throw new Exception("baseline");
    var result=Slot(screen,q,Choose(screen,q,new List<Rectangle>{q}));
    int overlap=Rectangle.Intersect(q,result).Width*Rectangle.Intersect(q,result).Height;
    int minimum=Enumerable.Range(1,6).Select(i=>Rectangle.Intersect(q,Slot(screen,q,i))).Min(r=>r.Width*r.Height);
    if(!screen.Contains(result)||overlap!=minimum)throw new Exception("placement");if(overlap>0)Console.WriteLine("No completely free slot: "+screen+" "+z);
    ++count;
   }
  Console.WriteLine(count+" simulated layouts; CPU sensor "+CpuTemp());
 }
}
