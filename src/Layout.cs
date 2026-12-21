using System;
using System.Drawing;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

sealed partial class IslandAssist {
 static readonly bool Ru=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";
 static string Tr(string ru,string en){return Ru?ru:en;}

 const string LayoutEndpoint="https://generativelanguage.googleapis.com/v1beta/models/gemini-3.1-flash-lite:generateContent";
 const string ApiPath=@"Software\LumaIsland\Private";
 const string ApiName="Gemini";
 volatile string personalKey=LoadApi();
 bool smartLayout {get{return !String.IsNullOrEmpty(personalKey);}}
 static byte[] ProtectApi(string key){
  var bytes=Encoding.UTF8.GetBytes(key);
  try{return ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);}
  finally{Array.Clear(bytes,0,bytes.Length);}
 }
 static string LoadApi(){
  try{
   using(var k=Registry.CurrentUser.OpenSubKey(ApiPath)){
    if(k==null)return null;
    var encrypted=k.GetValue(ApiName) as byte[];
    if(encrypted==null)return null;
    var bytes=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
    try{return Encoding.UTF8.GetString(bytes);}finally{Array.Clear(bytes,0,bytes.Length);}
   }
  }catch{return null;}
 }
 void ReportKey(){
  using(var key=Registry.CurrentUser.CreateSubKey(Base+@"\Options"))
   key.SetValue("PersonalGemini",smartLayout?1:0);
 }
 void StoreKey(string next){
  using(var k=Registry.CurrentUser.CreateSubKey(ApiPath)){
   if(next==null)k.DeleteValue(ApiName,false);
   else k.SetValue(ApiName,ProtectApi(next),RegistryValueKind.Binary);
  }
  personalKey=next;ReportKey();warned=false;State(0);settledBody=null;
  lock(layoutCache){layoutCache.Clear();nextLayoutQuery=DateTime.MinValue;}
  generation++;delay.Stop();delay.Start();Reply(35,0);
 }
 Form keyWindow;
 void ConfigureGemini(){
  if(keyWindow!=null){keyWindow.Activate();return;}
  var f=keyWindow=new Form{Text="Luma Island · Gemini",StartPosition=FormStartPosition.CenterScreen,
    ClientSize=new Size(506,394),BackColor=Color.FromArgb(27,29,38),ForeColor=Color.White,
    FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,TopMost=true,
    Font=new Font("Segoe UI",10f),AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi};
  var heading=new Label{Text=smartLayout?Tr("Заменить личный ключ Gemini","Replace personal Gemini key"):Tr("Подключить Gemini","Connect Gemini"),Bounds=new Rectangle(22,16,440,32),Font=new Font("Segoe UI",14,FontStyle.Bold)};
  var model=new Label{Text=Tr("Модель выбрана · Gemini 3.1 Flash-Lite","Selected model · Gemini 3.1 Flash-Lite"),Bounds=new Rectangle(22,51,464,24),ForeColor=Color.LightSkyBlue};
  var text=new Label{Text=Tr("1. Откройте Google AI Studio по ссылке ниже.\r\n2. Нажмите Create API key, выберите проект и скопируйте ключ.\r\n3. Вставьте его сюда и нажмите «Проверить и сохранить».","1. Open Google AI Studio using the link below.\r\n2. Click Create API key, select a project and copy your key.\r\n3. Paste it here and click Verify and save."),Bounds=new Rectangle(22,81,464,84)};
  var privacy=new Label{Text=Tr("В Google уходит схема без снимков и текста. Используется квота вашего проекта. Без ключа размещение локальное.","Google receives rectangles only, no screen images or text. Your project quota applies. Without a key placement is local."),Bounds=new Rectangle(22,276,462,58),ForeColor=Color.LightSteelBlue};
  var input=new TextBox{UseSystemPasswordChar=true,MaxLength=256,Bounds=new Rectangle(24,201,458,28),BackColor=Color.FromArgb(49,52,65),ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle};
  var link=new LinkLabel{Text=Tr("Получить ключ в Google AI Studio","Get a key in Google AI Studio"),Bounds=new Rectangle(22,169,459,24),LinkColor=Color.LightSkyBlue};
  link.LinkClicked+=delegate{try{System.Diagnostics.Process.Start("https://aistudio.google.com/apikey");}catch{}};
  var msg=new Label{Text=smartLayout?Tr("Ключ сохранён для текущей учётной записи Windows.","Key saved for this Windows account."):Tr("Вставьте свой ключ в поле выше.","Paste your key in the field above."),Bounds=new Rectangle(22,232,464,42),ForeColor=Color.LightSteelBlue};
  var save=new Button{Text=Tr("Проверить и сохранить","Verify and save"),Bounds=new Rectangle(246,342,236,36),BackColor=Color.FromArgb(61,85,148),FlatStyle=FlatStyle.Flat};
  var local=new Button{Text=smartLayout?Tr("Удалить ключ","Delete key"):Tr("Оставить локально","Keep local"),Bounds=new Rectangle(22,342,205,36),FlatStyle=FlatStyle.Flat};
  local.Click+=delegate{
   try{if(smartLayout)StoreKey(null);f.Close();}catch{msg.Text=Tr("Не удалось удалить ключ.","Unable to remove key.");}
  };
  save.Click+=async delegate{
   string candidate=input.Text.Trim();
   if(candidate.Length<20||candidate.Any(c=>c<33||c>126)){msg.Text=Tr("Проверьте формат ключа.","Check the key format.");return;}
   save.Enabled=local.Enabled=input.Enabled=false;msg.Text=Tr("Проверяем на тестовой схеме…","Checking with a test layout…");
   try{
    int n=await System.Threading.Tasks.Task.Run(()=>AskLayout("[[[30,0,60,5],[0,0,30,5]],[[70,0,100,10]]]",candidate,new[]{"0","1"}));
    if(f.IsDisposed||closing)return;
    if(n!=0&&n!=1)throw new InvalidOperationException();
    StoreKey(candidate);f.Close();Note(Tr("Личный ключ Gemini проверен и сохранён.","Personal Gemini key verified and saved."));
   }catch(Exception ex){
    if(f.IsDisposed)return;
    var we=ex as WebException;var response=we==null?null:we.Response as HttpWebResponse;
    msg.Text=response!=null&&(int)response.StatusCode==429?Tr("Лимит Gemini исчерпан. Повторите позже.","Gemini quota reached. Please try again later."):Tr("Не удалось сохранить ключ. Проверьте доступ к Gemini и сеть.","Could not save key. Check Gemini access and connection.");
    if(response!=null)response.Close();
    save.Enabled=local.Enabled=input.Enabled=true;
   }
  };
  f.Controls.AddRange(new Control[]{heading,model,text,input,link,msg,privacy,save,local});
  f.AcceptButton=save;f.Shown+=delegate{input.Focus();};
  f.FormClosed+=delegate{input.Clear();keyWindow=null;};f.Show();
 }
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
 sealed class GeminiReply {
  public Candidate[] candidates {get;set;}
  public class Candidate {public MessageBody content {get;set;}}
  public class MessageBody {public Part[] parts {get;set;}}
  public class Part {public string text {get;set;}}
 }
 static int AskLayout(string body,string key,string[] allowed){
  if(String.IsNullOrEmpty(key)||allowed.Length<2)return -1;
  var json=new JavaScriptSerializer();
  string prompt="Pick one allowed desktop overlay slot. Input [slots,obstacles], rectangles [left,top,right,bottom] on a 100x100 grid. Prefer clear top center, then a stable edge far from obstacles. Return one digit. "+body;
  var payload=new{contents=new[]{new{parts=new[]{new{text=prompt}}}},
    generationConfig=new{maxOutputTokens=256,responseMimeType="text/x.enum",responseSchema=new{type="STRING",@enum=allowed},thinkingConfig=new{thinkingLevel="minimal"}}};
  byte[] data=Encoding.UTF8.GetBytes(json.Serialize(payload));
  var req=(HttpWebRequest)WebRequest.Create(LayoutEndpoint);
  req.Headers["x-goog-api-key"]=key;
  req.Method="POST";req.ContentType="application/json";req.AllowAutoRedirect=false;
  req.Timeout=6500;req.ReadWriteTimeout=6500;req.ContentLength=data.Length;
  using(var stream=req.GetRequestStream())stream.Write(data,0,data.Length);
  using(var response=(HttpWebResponse)req.GetResponse())
  using(var reader=new System.IO.StreamReader(response.GetResponseStream())){
   char[] chars=new char[32768];int len=reader.ReadBlock(chars,0,chars.Length);
   if(len==chars.Length)return -1;
   var reply=json.Deserialize<GeminiReply>(new string(chars,0,len));
   string slot=reply.candidates[0].content.parts[0].text.Trim();
   return allowed.Contains(slot)?slot[0]-48:-1;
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
  // the additional local positions without spending the personal quota.
  var allowed=Enumerable.Range(0,7).Where(i=>SafeChoice(i,area,original,boxes)).Select(i=>i.ToString()).ToArray();
  string token=personalKey;
  if(allowed.Length<2||String.IsNullOrEmpty(token))return local;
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
    if(token!=personalKey)return;
    int n=AskLayout(body,token,allowed);
    if(token!=personalKey)return;
    if(!smartLayout||closing)return;
    if(n<0)throw new InvalidOperationException();
    lock(layoutCache){
     if(layoutCache.Count>=128)layoutCache.Clear();
     layoutCache[body]=n;
    }
   }catch(Exception ex){
    var web=ex as WebException;
    if(web!=null&&web.Response!=null)web.Response.Close();
    if(token!=personalKey)return;
    lock(layoutCache)nextLayoutQuery=DateTime.UtcNow.AddMinutes(5);
    if(!closing&&smartLayout)PostMessage(Handle,Msg,(IntPtr)34,IntPtr.Zero);
   }finally{Interlocked.Exchange(ref cloudInFlight,0);if(!closing)PostMessage(Handle,Msg,(IntPtr)35,(IntPtr)generation);}
  });
  return local;
 }
 void ReportPanel(){
  var v=String.IsNullOrEmpty(lastApp)?-1:(int)Registry.GetValue(Pref,lastApp,0);
  Reply(31,v+1);
  Reply(33,Volatile.Read(ref fetching)!=0?1:updateStatus.StartsWith(Tr("Установлена актуальная","Up to date"))?2:updateStatus.Contains(Tr("повтор","retry"))?3:0);
 }
}
