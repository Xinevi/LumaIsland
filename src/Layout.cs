using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

sealed partial class IslandAssist {
 const string LayoutEndpoint="https://luma-island-layout.scrapspank.workers.dev/v1/slot";
 volatile bool smartLayout=Object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\LumaIsland\Options","LayoutAI",0),1);
 readonly Dictionary<string,int> layoutCache=new Dictionary<string,int>();
 DateTime nextLayoutQuery;
 int cloudInFlight;
 bool warned;
 static int[] Grid(Rectangle r,Rectangle area){
  var clip=Rectangle.Intersect(area,r);
  if(clip.Width<=0||clip.Height<=0)return null;
  return new[]{(clip.Left-area.Left)*100/area.Width,(clip.Top-area.Top)*100/area.Height,
     ((clip.Right-area.Left)*100+area.Width-1)/area.Width,((clip.Bottom-area.Top)*100+area.Height-1)/area.Height};
 }
 // Send only quantized geometry, never window titles, process names, text or screen pixels.
 static string LayoutBody(Rectangle area,Rectangle original,List<Rectangle> boxes){
  if(area.Width<original.Width+32||area.Height<original.Height+24)return null;
  var slots=Enumerable.Range(0,7).Select(i=>Slot(area,original,i)).ToArray();
  if(slots.Any(s=>!area.Contains(s)))return null;
  var zones=boxes as Obstacles;
  var rows=boxes.Where(b=>slots.Any(s=>b.IntersectsWith(s))||(zones!=null&&zones.video.Contains(b)))
    .OrderByDescending(b=>zones!=null&&zones.video.Contains(b))
    .ThenByDescending(b=>b.IntersectsWith(original)).ThenByDescending(b=>(long)b.Width*b.Height)
    .Take(32).Select(b=>Grid(b,area)).Where(b=>b!=null).ToArray();
  if(rows.Length==0)return null;
  return new JavaScriptSerializer().Serialize(new[]{slots.Select(s=>Grid(s,area)).ToArray(),rows});
 }
 static int AskLayout(string body){
  byte[] data=Encoding.ASCII.GetBytes(body);
  var req=(HttpWebRequest)WebRequest.Create(LayoutEndpoint);
  req.Method="POST";req.ContentType="application/json";req.AllowAutoRedirect=false;
  req.Timeout=6500;req.ReadWriteTimeout=6500;req.ContentLength=data.Length;
  using(var stream=req.GetRequestStream())stream.Write(data,0,data.Length);
  using(var response=(HttpWebResponse)req.GetResponse())
  using(var stream=response.GetResponseStream()){
   int n=stream.ReadByte()-48;
   return n>=0&&n<=6&&stream.ReadByte()==-1?n:-1;
  }
 }
 static bool SafeChoice(int n,Rectangle area,Rectangle origin,List<Rectangle> boxes){
  if(n<0||n>12)return false;
  var rect=Slot(area,origin,n);
  return area.Contains(rect)&&!boxes.Any(r=>r.IntersectsWith(rect));
 }
 // Move immediately using local rules. Cache the remote recommendation for the next
 // encounter instead of moving twice while the user is aiming at the island.
 int Suggest(Rectangle area,Rectangle original,List<Rectangle> boxes,int local,int epoch,IntPtr window){
  if(!smartLayout||local==0||closing)return local;
  // The cloud API understands the seven original slots. With fewer than two safe choices use
  // the additional local positions without spending the shared quota.
  if(Enumerable.Range(0,7).Where(i=>SafeChoice(i,area,original,boxes)).Take(2).Count()<2)return local;
  var body=LayoutBody(area,original,boxes);if(body==null)return local;
  lock(layoutCache){
   int n;
   jobBody=body;
   if(layoutCache.TryGetValue(body,out n)){
    if(!SafeChoice(n,area,original,boxes)){jobState=5;return local;}
    // A late reply must not move a settled island a second time.
    if(settledWindow==window&&settledBody==body&&local!=n&&SafeChoice(local,area,original,boxes)){
     jobState=2;return local;
    }
    jobState=3;return n;
   }
   if(DateTime.UtcNow<nextLayoutQuery||Interlocked.Exchange(ref cloudInFlight,1)!=0){
    jobState=cloudInFlight!=0?1:DateTime.UtcNow.AddMinutes(1)<nextLayoutQuery?4:0;
    return local;
   }
   jobState=1;
   nextLayoutQuery=DateTime.UtcNow.AddSeconds(65);
  }
  ThreadPool.QueueUserWorkItem(delegate{
   try{
    if(!smartLayout||closing)return;
    int n=AskLayout(body);
    if(!smartLayout||closing)return;
    if(n<0)throw new InvalidOperationException();
    lock(layoutCache){
     if(layoutCache.Count>=128)layoutCache.Clear();
     layoutCache[body]=n;
    }
   }catch(Exception ex){
    var web=ex as WebException;
    if(web!=null&&web.Response!=null)web.Response.Close();
    lock(layoutCache)nextLayoutQuery=DateTime.UtcNow.AddMinutes(5);
    if(!closing&&smartLayout)PostMessage(Handle,Msg,(IntPtr)34,IntPtr.Zero);
   }finally{Interlocked.Exchange(ref cloudInFlight,0);if(!closing)PostMessage(Handle,Msg,(IntPtr)35,(IntPtr)generation);}
  });
  return local;
 }
 void ReportPanel(){
  var v=String.IsNullOrEmpty(lastApp)?-1:(int)Registry.GetValue(Pref,lastApp,0);
  Reply(31,v+1);
  Reply(33,Volatile.Read(ref fetching)!=0?1:updateStatus.StartsWith("Установлена актуальная")?2:updateStatus.Contains("повтор")?3:0);
 }
}
