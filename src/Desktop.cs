using System;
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
     if(channel!="CPU temperature"&&channel!="CPU package temperature")continue;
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
 static int CpuTemp(){
  int direct=AfterburnerCpu();if(direct>=0)return direct;
  foreach(var ns in new[]{@"root\LibreHardwareMonitor",@"root\OpenHardwareMonitor"}){
   try{
    using(var q=new ManagementObjectSearcher(ns,"SELECT Identifier,Name,Value FROM Sensor WHERE SensorType='Temperature'"))
    using(var items=q.Get()){
     foreach(ManagementObject row in items)using(row){
      string id=(row["Identifier"]+"").ToLowerInvariant(),name=(row["Name"]+"").ToLowerInvariant();
      if(!id.Contains("cpu")||!new[]{"cpu package","cpu core","cpu (tctl/tdie)","core (tctl/tdie)","cpu die (average)","cpu cores"}.Contains(name))continue;
      if(row["Value"]==null)continue;
      double x=Convert.ToDouble(row["Value"]);if(x>0&&x<=130)return (int)Math.Round(x);
     }
    }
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
 void Launch(int app,int request){
  try{
   var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
   var roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
   string exe=app==1?Path.Combine(roaming,@"Spotify\Spotify.exe"):Path.Combine(local,@"Programs\YandexMusic\Яндекс Музыка.exe");
   var h=Find(app==1?"Spotify":"Яндекс Музыка");
   if(h!=IntPtr.Zero)Front(h);
   else if(File.Exists(exe))Process.Start(exe);
   else{
    string id=app==1?"SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify":"ru.yandex.desktop.music";
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
    dynamic folder=shell.NameSpace("shell:AppsFolder");
    if(folder==null||folder.ParseName(id)==null){Note("Приложение не найдено. Установите его и запустите первый трек.");return;}
    Process.Start("explorer.exe",@"shell:AppsFolder\"+id);
   }
   Reply(24,(request<<2)|app);
  }catch{Note("Не удалось запустить плеер. Откройте его вручную.");}
 }
 void OpenKde(){
  foreach(string folder in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs")}){
   string exe=Path.Combine(folder,@"KDE Connect\bin\kdeconnect-app.exe");
   if(File.Exists(exe)){try{Process.Start(exe);return;}catch{}}
  }
  Note("Нужен KDE Connect x64 на ПК и телефоне. В одной сети Wi-Fi примите запрос сопряжения и разрешите передачу заряда.");
 }
 void SettingsForm(){
  if(form!=null&&!form.IsDisposed){form.Activate();return;}
  var f=form=new Form{Text="Luma Island   ·   Параметры",Font=MenuFont,Size=new Size(720,650),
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
  g.Columns.Add("name","Параметр");g.Columns[0].ReadOnly=true;g.Columns[0].FillWeight=170;
  g.Columns.Add("val","Значение");
  string sub=Base+@"\Settings";
  using(var key=Registry.CurrentUser.OpenSubKey(sub)){
   foreach(var name in key.GetValueNames().Where(n=>!n.StartsWith("Modules.Transfer",StringComparison.OrdinalIgnoreCase) && n!="Modules.QuickLookup" && !n.StartsWith("Shortcuts.Lookup",StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x)){var value=key.GetValue(name);var r=g.Rows[g.Rows.Add(Names.ContainsKey(name)?Names[name]:name,value.ToString())];r.Tag=value;r.Cells[0].ToolTipText=name;}
  }
  var searchBox=new Panel{Dock=DockStyle.Top,Height=48,Padding=new Padding(12,10,12,8),BackColor=PanelInk};
  var search=new TextBox{Dock=DockStyle.Fill,BackColor=PanelInk,ForeColor=MainInk,BorderStyle=BorderStyle.None,AccessibleName="Поиск по параметрам"};
  searchBox.Controls.Add(search);
  searchBox.Controls.Add(new Label{Text="Поиск",ForeColor=AccentInk,Dock=DockStyle.Left,Width=67});
  searchBox.Click+=delegate{search.Focus();};
  search.TextChanged+=delegate{g.CurrentCell=null;foreach(DataGridViewRow row in g.Rows)row.Visible=(row.Cells[0].Value.ToString()+row.Cells[0].ToolTipText).IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0;};
  var guide=new Label{Dock=DockStyle.Top,Height=56,ForeColor=MutedInk,Text="1 — включить, 0 — выключить\r\nОставьте город пустым для определения по IP."};
  var bar=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=54,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,10,0,0)};
  var save=new Button{Text="Сохранить",BackColor=AccentInk,ForeColor=CanvasInk};
  var widgets=new Button{Text="Виджеты и главная",BackColor=EdgeInk,ForeColor=MainInk};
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
     guide.Text="Проверьте параметр «"+row.Cells[0].Value+"».\r\n"+(row.Tag is int?"Введите целое число.":"Максимум 1024 символа.");return;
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
