using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

sealed partial class IslandAssist {
 const string Api="https://api.github.com/repos/Xinevi/LumaIsland";
 const string Asset="LumaIsland-Setup.exe";
 const string Downloads="https://github.com/Xinevi/LumaIsland/releases/download/";
 const string Current="1.0.7";
 public class Project {public long id{get;set;} public string full_name{get;set;}}
 public class Release {public long id{get;set;} public string tag_name{get;set;} public bool draft{get;set;} public bool prerelease{get;set;} public FileAsset[] assets{get;set;}}
 public class FileAsset {public string name{get;set;} public string digest{get;set;} public string browser_download_url{get;set;} public long size{get;set;}}
 volatile bool closing;
 int fetching;
 volatile string updateStatus=Tr("Проверка обновлений…","Checking for updates…");
 static byte[] Download(string url,int limit){
  for(int n=0;n<5;n++){
   var uri=new Uri(url);
   if(uri.Scheme!="https"||!uri.IsDefaultPort||!new[]{"api.github.com","github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"}.Contains(uri.Host))throw new InvalidDataException();
   var r=(HttpWebRequest)WebRequest.Create(uri);r.Timeout=15000;r.ReadWriteTimeout=15000;r.AllowAutoRedirect=false;r.UserAgent="LumaIsland/"+Current;
   using(var response=(HttpWebResponse)r.GetResponse()){
    if((int)response.StatusCode>=300&&(int)response.StatusCode<=399){url=new Uri(uri,response.Headers["Location"]).AbsoluteUri;continue;}
    if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>limit)throw new InvalidDataException();
    using(var input=response.GetResponseStream())using(var output=new MemoryStream()){
     byte[] b=new byte[16384];int len;
     while((len=input.Read(b,0,b.Length))>0){if(output.Length+len>limit)throw new InvalidDataException();output.Write(b,0,len);}
     return output.ToArray();
    }
   }
  }
  throw new InvalidDataException();
 }
 static T Metadata<T>(string path){return new JavaScriptSerializer().Deserialize<T>(Encoding.UTF8.GetString(Download(Api+path,1024*1024)));}
 static byte[] Fetch(Release rel,string file,int limit){
  var a=rel.assets.Single(x=>x.name==file);
  if(a.browser_download_url!=Downloads+rel.tag_name+"/"+file||a.size<=0||a.size>limit)throw new InvalidDataException();
  var bytes=Download(a.browser_download_url,limit);
  using(var sha=SHA256.Create()){
   var digest="sha256:"+BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
   if(bytes.Length!=a.size||digest!=a.digest)throw new InvalidDataException();
  }
  return bytes;
 }
 static bool Signed(byte[] data,byte[] sig){
  using(var key=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey}))
  using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("release.pub"))){
    key.FromXmlString(reader.ReadToEnd());return key.VerifyData(data,"SHA256",sig);
  }
 }
 string RunUpdate(){
  var project=Metadata<Project>("");
  if(project.id!=1503652073||project.full_name!="Xinevi/LumaIsland")throw new InvalidDataException();
  var rel=Metadata<Release>("/releases/latest");
  Version next;
  // Ignore responses cached before the public version reset.
  if(rel.id<=489908248)return Tr("Ожидание новой линейки релизов · повторить","Waiting for new releases · retry");
  if(rel.draft||rel.prerelease||!Version.TryParse(rel.tag_name.Substring(1),out next)||rel.tag_name!="v"+next.ToString(3))throw new InvalidDataException();
  if(next<=Version.Parse(Current))return Tr("Установлена актуальная версия · ","Up to date · ")+Current;
  var bytes=Fetch(rel,Asset,67108864);
  if(!Signed(bytes,Fetch(rel,Asset+".sig",4096)))throw new InvalidDataException();
  string cache=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaIsland","Updates");
  Directory.CreateDirectory(cache);
  string path=Path.Combine(cache,Guid.NewGuid().ToString("N")+".exe");
  using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(bytes,0,bytes.Length);}
  using(var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
   if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new InvalidDataException();
   if(!closing&&IsWindow(host))Process.Start(new ProcessStartInfo(path,"/update "+next.ToString(3)){UseShellExecute=false});
  }
  return Tr("Установка ","Installing ")+next;
 }
 void UpdateCheck(){
  if(Interlocked.Exchange(ref fetching,1)!=0)return;
  updateStatus=Tr("Проверка обновлений…","Checking for updates…");
  ThreadPool.QueueUserWorkItem(delegate{
   bool error=false;
   try{updateStatus=RunUpdate();}
   catch(WebException){updateStatus=Tr("GitHub недоступен · повторить проверку","GitHub unavailable · retry check");error=true;}
   catch{updateStatus=Tr("Сбой проверки релиза · повторить","Release check failed · retry");error=true;}
   finally{Interlocked.Exchange(ref fetching,0);}
   if(!closing)PostMessage(Handle,Msg,(IntPtr)27,error?(IntPtr)1:IntPtr.Zero);
  });
 }
 static int VerifyFile(string file){
  var bytes=File.ReadAllBytes(file);var sig=File.ReadAllBytes(file+".sig");
  if(!Signed(bytes,sig))return 1;
  bytes[bytes.Length/2]^=1;
  return Signed(bytes,sig)?2:0;
 }
}
