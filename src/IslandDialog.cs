using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

// Shared surface for setup and account-scoped settings. All bounds in 96-DPI units.
internal sealed class IslandDialog : Form {
 internal static readonly Color Ink=Color.FromArgb(242,245,252), Dim=Color.FromArgb(174,185,204),
 Mint=Color.FromArgb(132,231,214), Surface=Color.FromArgb(22,26,35), Well=Color.FromArgb(36,43,56);
 [DllImport("user32.dll")] static extern bool ReleaseCapture();
 [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
 static GraphicsPath Shape(Rectangle r,int d){
  var p=new GraphicsPath();
  p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
  p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
 }
 static void Round(Control c,int diameter){
  if(c.Width<diameter||c.Height<diameter)return;
  using(var path=Shape(c.ClientRectangle,diameter)){var old=c.Region;c.Region=new Region(path);if(old!=null)old.Dispose();}
 }
 void Drag(object sender,MouseEventArgs e){
  if(e.Button==MouseButtons.Left){ReleaseCapture();SendMessage(Handle,161,(IntPtr)2,IntPtr.Zero);}
 }
 internal IslandDialog(string title,string section,int height){
  SuspendLayout();
  DoubleBuffered=true;Text=title;Font=new Font("Segoe UI",10);
  Icon=Icon.ExtractAssociatedIcon(typeof(IslandDialog).Assembly.Location);
  AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.None;
  BackColor=Surface;ForeColor=Ink;ClientSize=new Size(504,height);
  MouseDown+=Drag;
  SizeChanged+=delegate{Round(this,Math.Max(16,Width*38/504));};
  Round(this,38);
  var logo=new PictureBox{Image=Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,Bounds=new Rectangle(26,22,26,26)};
  logo.MouseDown+=Drag;Controls.Add(logo);
  LabelAt("Luma Island",62,22,110,26,11,Ink,true).MouseDown+=Drag;
  LabelAt(section,171,23,252,26,9.5f,Dim).MouseDown+=Drag;
  var close=ActionButton("×",446,18,34,false,34);
  close.BackColor=Surface;close.ForeColor=Dim;close.Font=new Font("Segoe UI",15);close.AccessibleName=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru"?"Закрыть":"Close";
  close.Click+=delegate{Close();};
 }
 internal Label LabelAt(string s,int x,int y,int w,int h,float size,Color color,bool bold=false){
  var label=new Label{Text=s,Bounds=new Rectangle(x,y,w,h),Font=new Font(bold?"Segoe UI Semibold":"Segoe UI",size),
   ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
  Controls.Add(label);return label;
 }
 internal Button ActionButton(string text,int x,int y,int width,bool primary,int height=42){
  var b=new Button{Text=text,Bounds=new Rectangle(x,y,width,height),FlatStyle=FlatStyle.Flat,
    Font=new Font("Segoe UI Semibold",10),BackColor=primary?Mint:Well,ForeColor=primary?Surface:Ink,Cursor=Cursors.Hand};
  b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(166,246,231):Color.FromArgb(50,59,76);
  b.SizeChanged+=delegate{Round(b,Math.Min(b.Height,22*b.Height/42));};
  Round(b,Math.Min(height,22));Controls.Add(b);return b;
 }
 internal void Finish(){
  foreach(Control c in Controls)if(c is Panel){
   var field=c;Round(c,22);field.SizeChanged+=delegate{Round(field,field.Height/2);};
  }
  ResumeLayout(true);PerformLayout();
 }
 protected override void OnPaint(PaintEventArgs e){
  base.OnPaint(e);
  float scale=ClientSize.Width/504f;
  using(var line=new Pen(Color.FromArgb(47,54,68),scale)){
   e.Graphics.DrawLine(line,28*scale,58*scale,476*scale,58*scale);
  }
 }
 internal static bool Notice(string heading,string message,string ok,string cancel=null){
  using(var f=new IslandDialog("Luma Island","",282)){
   f.LabelAt(heading,24,63,460,40,17,Ink,true);
   f.Controls.Add(new TextBox{Text=message,Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,
    ScrollBars=message.Length>175?ScrollBars.Vertical:ScrollBars.None,BackColor=Surface,ForeColor=Dim,
    Bounds=new Rectangle(28,116,448,80),TabStop=false});
   var accept=f.ActionButton(ok,270,216,206,true);accept.DialogResult=DialogResult.OK;f.AcceptButton=accept;
   if(cancel!=null){var no=f.ActionButton(cancel,28,216,222,false);no.DialogResult=DialogResult.Cancel;f.CancelButton=no;}
   f.Finish();return f.ShowDialog()==DialogResult.OK;
  }
 }
}
