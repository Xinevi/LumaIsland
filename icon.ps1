# Original multi-resolution Windows icon. Draw each size separately at 4x.
Add-Type -AssemblyName System.Drawing
function New-IslandIcon([string]$Path) {
 if(-not ('LumaIcon' -as [type])){
 Add-Type -ReferencedAssemblies System.Drawing.Common,System.Drawing.Primitives,System.Drawing,System.Private.Windows.Core,System.Private.Windows.GdiPlus -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class LumaIcon {
 static GraphicsPath Round(float x,float y,float w,float h,float d){
  var p=new GraphicsPath();
  p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
  p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
  p.CloseFigure();return p;
 }
 static Color C(int rgb){return Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255);}
 static LinearGradientBrush Grad(float y,float h,int a,int b,float angle=90){
  return new LinearGradientBrush(new RectangleF(0,y,64,h),C(a),C(b),angle);
 }
 static byte[] Draw(int size){
  bool tiny=size<=24;
  using(var b=new Bitmap(size*4,size*4))
  using(var g=Graphics.FromImage(b)){
   g.SmoothingMode=SmoothingMode.AntiAlias;
   g.ScaleTransform(size/16f,size/16f);
   using(var tile=Round(2,2,60,60,32))
   using(var bg=Grad(0,64,0x78F8FF,0x5744EC,58))
   using(var sea=Grad(15,49,0x317CFF,0x3725A3,76))
   using(var light=Grad(0,64,0xF2FFFE,0x55DDE8,110))
   using(var band=new GraphicsPath())
   using(var glow=new GraphicsPath()){
    g.FillPath(bg,tile);
    g.SetClip(tile);
    band.AddBezier(-4,17,22,7,18,56,69,21);band.AddLine(69,21,68,68);band.AddLine(68,68,-4,68);
    g.FillPath(sea,band);
    glow.AddBezier(-4,48,26,69,42,4,69,24);
    glow.AddBezier(69,24,49,18,36,73,-4,55);
    g.FillPath(light,glow);
    g.ResetClip();
    using(var p=new Pen(Color.FromArgb(132,227,253,255),1.4f))g.DrawPath(p,tile);
   }
   using(var lens=Round(6,19,52,26,26))
   using(var rim=Grad(18,28,0xFFFFFF,0x88CCFF,70))
   using(var ink=Grad(19,26,0x233359,0x070919))
   using(var edge=new Pen(rim,tiny?2.5f:1.5f)){
    g.FillPath(ink,lens);g.DrawPath(edge,lens);
   }
   using(var star=new GraphicsPath()){
    star.AddBezier(22,21,23.5f,29,25,30.5f,33,32);
    star.AddBezier(33,32,25,33.5f,23.5f,35,22,43);
    star.AddBezier(22,43,20.5f,35,19,33.5f,11,32);
    star.AddBezier(11,32,19,30.5f,20.5f,29,22,21);
    g.FillPath(Brushes.White,star);
   }
   using(var dot=Grad(26,12,0xB2FFFF,0x37CFF8,68))g.FillEllipse(dot,39,27,10,10);
   using(var small=new Bitmap(size,size))
   using(var output=Graphics.FromImage(small))
   using(var buf=new MemoryStream()){
    output.InterpolationMode=InterpolationMode.HighQualityBicubic;
    output.PixelOffsetMode=PixelOffsetMode.HighQuality;
    output.DrawImage(b,new Rectangle(0,0,size,size));
    small.Save(buf,ImageFormat.Png);return buf.ToArray();
   }
  }
 }
 public static void Save(string file){
  int[] sizes={16,20,24,32,40,48,64,96,128,256};
  byte[][] images=new byte[sizes.Length][];
  using(var w=new BinaryWriter(File.Create(file))){
   w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
   int offset=6+16*sizes.Length;
   for(int i=0;i<sizes.Length;i++){
    var b=images[i]=Draw(sizes[i]);var n=(byte)sizes[i];
    w.Write(n);w.Write(n);w.Write((short)0);w.Write((short)1);w.Write((short)32);
    w.Write(b.Length);w.Write(offset);offset+=b.Length;
   }
   foreach(var b in images)w.Write(b);
  }
 }
}
'@
 }
 [LumaIcon]::Save($Path)
}
