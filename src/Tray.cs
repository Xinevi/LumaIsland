using System;
using System.IO;
using System.Threading;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Collections.Generic;
using Microsoft.Win32;

sealed partial class IslandAssist {
 static readonly Color PanelInk=Color.FromArgb(28,30,37), CanvasInk=Color.FromArgb(19,21,27),
    MainInk=Color.FromArgb(245,246,251),MutedInk=Color.FromArgb(180,188,203),
    EdgeInk=Color.FromArgb(57,61,73),AccentInk=Color.FromArgb(155,224,246);
 static readonly Font MenuFont=new Font("Segoe UI",10);
 static readonly DarkRenderer Ink=new DarkRenderer();

 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int val,int len);
 [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]static extern int SetWindowTheme(IntPtr h,string theme,string id);
 static void DarkFrame(IntPtr h){
  int on=1,round=2;
  DwmSetWindowAttribute(h,20,ref on,4);DwmSetWindowAttribute(h,33,ref round,4);
 }
 sealed class DarkRenderer:ToolStripProfessionalRenderer {
  public DarkRenderer(){RoundedEdges=false;}
  protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){
   e.Graphics.Clear(PanelInk);
  }
  protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
  protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
   using(var p=new Pen(EdgeInk))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
  }
  protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
   if(!e.Item.Enabled||(!e.Item.Selected&&!e.Item.Pressed))return;
   int w=e.Item.Width-8,h=e.Item.Height-2; if(w<14||h<14)return;
   var saved=e.Graphics.Save();e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
   using(var path=new GraphicsPath())using(var brush=new SolidBrush(Color.FromArgb(53,61,76))){
    path.AddArc(4,1,12,12,180,90);path.AddArc(w-8,1,12,12,270,90);
    path.AddArc(w-8,h-11,12,12,0,90);path.AddArc(4,h-11,12,12,90,90);
    path.CloseFigure();e.Graphics.FillPath(brush,path);
   }
   e.Graphics.Restore(saved);
  }
  protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
   e.TextColor=e.Item.Enabled?MainInk:Color.FromArgb(151,158,174);
   base.OnRenderItemText(e);
  }
  protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){
   e.ArrowColor=e.Item.Enabled?MutedInk:EdgeInk;base.OnRenderArrow(e);
  }
  protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e){
   var b=e.ImageRectangle;float x=b.Left+b.Width/2f,y=b.Top+b.Height/2f;
   var saved=e.Graphics.Save();e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
   using(var pen=new Pen(AccentInk,2f)){
    pen.StartCap=pen.EndCap=LineCap.Round;
    e.Graphics.DrawLines(pen,new[]{new PointF(x-5,y),new PointF(x-1,y+3),new PointF(x+5,y-4)});
   }
   e.Graphics.Restore(saved);
  }
  protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
   int y=e.Item.Height/2;
   using(var p=new Pen(EdgeInk))e.Graphics.DrawLine(p,10,y,e.Item.Width-10,y);
  }
 }
 static void ApplyMenuStyle(ToolStripDropDown menu){
  menu.Renderer=Ink;menu.BackColor=PanelInk;menu.ForeColor=MainInk;
  menu.Font=MenuFont;menu.Padding=new Padding(2,5,2,5);
  menu.ShowItemToolTips=false;
  menu.HandleCreated+=delegate{DarkFrame(menu.Handle);};
  menu.ItemAdded+=delegate(object sender,ToolStripItemEventArgs e){
   if(e.Item is ToolStripMenuItem){
    e.Item.ForeColor=MainInk;e.Item.BackColor=PanelInk;e.Item.Padding=new Padding(2,5,6,5);
   }
  };
 }
 static ContextMenuStrip Popup(){
  var menu=new ContextMenuStrip();ApplyMenuStyle(menu);return menu;
 }
 static ToolStripMenuItem Group(ToolStripItemCollection target,string title){
  var item=new ToolStripMenuItem(title);
  ApplyMenuStyle(item.DropDown);target.Add(item);return item;
 }

 // Synchronous query only when opening a menu. The response is copied here
 // before any controls are built, so the renderer never waits for the user.
 [StructLayout(LayoutKind.Sequential)]struct Packet{public IntPtr kind;public int bytes;public IntPtr data;}
 [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
 static extern IntPtr SendMessageTimeout(IntPtr h,int msg,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
 bool accepting;
 string response;
 void ReceiveMenu(ref Message m){
  if(!accepting||m.WParam!=host||m.LParam==IntPtr.Zero)return;
  var p=(Packet)Marshal.PtrToStructure(m.LParam,typeof(Packet));
  if(p.kind!=(IntPtr)0x4c554d41||p.data==IntPtr.Zero||p.bytes<10||p.bytes>131070||(p.bytes&1)!=0)return;
  response=Marshal.PtrToStringUni(p.data,p.bytes/2);
  m.Result=(IntPtr)1;
 }
 bool ReadMenu(ToolStripItemCollection target,int kind){
  response=null;accepting=true;
  IntPtr result;
  try{
   if(SendMessageTimeout(host,Msg,(IntPtr)12,(IntPtr)kind,2,350,out result)==IntPtr.Zero||
      result==IntPtr.Zero||response==null)return false;
  }finally{accepting=false;}
  var data=response;response=null;
  int generation=data[0],i=1;
  var groups=new ToolStripItemCollection[8];groups[0]=target;
  var app=lastApp;
  var pref=String.IsNullOrEmpty(app)?null:Registry.GetValue(Pref,app,0);
  while(i<data.Length){
   if(i+4>data.Length)return false;
   int d=data[i++],cmd=data[i++],flags=data[i++],len=data[i++];
   if(d>=groups.Length-1||groups[d]==null||i+len>data.Length)return false;
   string name=data.Substring(i,len).Replace("&","&&");i+=len;
   var items=groups[d];
   if((flags&1)!=0){items.Add(new ToolStripSeparator());continue;}
   bool subgroup=(flags&2)!=0;
   var item=subgroup?Group(items,name):new ToolStripMenuItem(name);
   item.Enabled=(flags&4)==0;item.Checked=(flags&8)!=0;
   if(subgroup){
    groups[d+1]=item.DropDownItems;
    if(name==Tr("Положение для приложения","Position for this app")){
      item.Enabled=!String.IsNullOrEmpty(app);
      if(item.Enabled)item.Text=Tr("Положение · ","Position · ")+app.Replace("&","&&");
    }
   }else{
    if(cmd>=31010&&cmd<=31016){
     int slot=cmd-31010;
     item.Checked=slot==(pref is int?(int)pref:0);
     item.Click+=delegate{RememberPosition(app,slot);};
    }else{
     int value=(generation<<16)|cmd;
     item.Click+=delegate{Reply(14,value);};
    }
    items.Add(item);
   }
  }
  return target.Count>0;
 }
 void RememberPosition(string app,int value){
  if(String.IsNullOrEmpty(app)||value<0||value>6)return;
  generation++;Registry.SetValue(Pref,app,value);
    if(lastApp==app){delay.Stop();delay.Start();}
 }
 void ShowSection(int kind){
  if(kind<0||kind>2)return;
  var p=Cursor.Position;
  var menu=Popup();
  if(!ReadMenu(menu.Items,kind)){menu.Dispose();Note(Tr("Не удалось открыть меню. Попробуйте ещё раз.","Could not open menu. Try again."));return;}
  if(kind==0){
   menu.Items.Add(new ToolStripSeparator());
   menu.Items.Add(Tr("Телефоны · KDE Connect","Phones · KDE Connect"),null,delegate{OpenKde();});
   var check=menu.Items.Add(updateStatus,null,delegate{UpdateCheck();});
   check.Enabled=Volatile.Read(ref fetching)==0;
  }
  DisplayPopup(menu,p);
 }
 static void DisplayPopup(ContextMenuStrip menu,Point p){
  menu.Closed+=delegate{if(menu.IsHandleCreated)menu.BeginInvoke((Action)delegate{menu.Dispose();});};
  var area=Screen.FromPoint(p).WorkingArea;var size=menu.GetPreferredSize(Size.Empty);
  menu.Show(new Point(Math.Max(area.Left,Math.Min(p.X,area.Right-size.Width)),
                      Math.Max(area.Top,Math.Min(p.Y,area.Bottom-size.Height))));
 }
 void InitTray(){
  var menu=Popup();menu.ShowImageMargin=true;
  tray=new NotifyIcon{Text="Luma Island 1.0.7",Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),ContextMenuStrip=menu,Visible=true};
  var boot=new ToolStripMenuItem(Tr("Запускать с Windows","Start with Windows"));
  boot.Click+=delegate{
   using(var key=Registry.CurrentUser.CreateSubKey(Run)){
    if(boot.Checked)key.DeleteValue("LumaIsland",false);
    else key.SetValue("LumaIsland","\""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Island.exe")+"\"");
   }
  };
  menu.Items.Add(boot);
  menu.Items.Add(Tr("Полностью закрыть","Quit Luma Island"),null,delegate{
    closing=true;
    try{using(var e=EventWaitHandle.OpenExisting(@"Local\LumaIsland.Exit"))e.Set();}catch{}
    Application.ExitThread();
  });
  menu.Opening+=delegate{
   using(var key=Registry.CurrentUser.OpenSubKey(Run))boot.Checked=key!=null&&key.GetValue("LumaIsland")!=null;
  };
  Application.ThreadExit+=delegate{closing=true;tray.Visible=false;};
  if(Environment.GetEnvironmentVariable("LUMA_RECOVERY")!="1")UpdateCheck();else updateStatus=Tr("Восстановлена предыдущая версия · повторить","Previous version restored · retry");
 }
}
