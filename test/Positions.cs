// Local integration test. Creates its own ordinary, floating and borderless windows.
using System;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
class Positions {
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr window,string key);
 [DllImport("user32.dll")]static extern bool SetProcessDpiAwarenessContext(IntPtr a);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect r);
 struct Rect{public int l,t,r,b;}
 static IntPtr island;
 static async Task Sample(Form f,string name){
  await Task.Delay(2000);Rect r;GetWindowRect(island,out r);
  Console.WriteLine("{0}: active={1} slot={2} stage={3},{4}",name,GetForegroundWindow()==f.Handle,GetProp(island,"IslandSlot").ToInt32()-1,r.l,r.t);
 }
 [STAThread] static void Main(){
  SetProcessDpiAwarenessContext((IntPtr)(-4));
  island=Process.GetProcessesByName("Island").Single().MainWindowHandle;
  var primary=Screen.PrimaryScreen.WorkingArea;
  var first=new Form{Text="Luma • test",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(primary.Left+primary.Width/2-260,primary.Top+1,520,220)};
  first.Controls.Add(new TextBox{Text="Test",Dock=DockStyle.Top});first.Controls.Add(new Button{Text="Test",Location=new Point(80,70),Width=230});
  first.Shown+=async delegate{
    try{
     first.Activate();await Sample(first,"input");
     first.Top=primary.Bottom-250;await Sample(first,"clear");
     using(var popup=new Form{Text="Test palette",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(primary.Left+primary.Width/2-180,primary.Top+3,360,125)}){
      popup.Controls.Add(new Button{Text="Test",Dock=DockStyle.Fill});
      popup.Show(first);popup.Activate();await Sample(popup,"floating");
     }
     first.Activate();await Sample(first,"clear again");
     first.FormBorderStyle=FormBorderStyle.None;
     first.Bounds=Screen.PrimaryScreen.Bounds;await Sample(first,"borderless");
     first.FormBorderStyle=FormBorderStyle.Sizable;first.Bounds=new Rectangle(primary.Left+primary.Width/2-260,primary.Top+1,520,220);
     await Sample(first,"restored");
    }finally{first.Close();}
  };
  Application.Run(first);
 }
}
