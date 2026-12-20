using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Text;
[assembly:System.Reflection.AssemblyVersion("1.0.2.0")]
class Meter: Form {
 WebView2 web=new WebView2();
 static string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaIsland","Meter");
 static string result=Path.Combine(dir,"result.txt");
 static int code=1;
 protected override bool ShowWithoutActivation {get{return true;}}
 [STAThread]static int Main(){Directory.CreateDirectory(dir); Application.EnableVisualStyles();Application.Run(new Meter());return code;}
 Meter(){
  ShowInTaskbar=false;Opacity=0;ClientSize=new Size(1160,760);Text="Интернетометр Яндекса";
  web.Dock=DockStyle.Fill;Controls.Add(web);Shown+=async(s,e)=>{try{await RunTest();}catch(Exception ex){code=6;File.WriteAllText(Path.Combine(dir,"error.txt"),ex.GetType().Name);}finally{Close();}};
  var timer=new Timer();timer.Interval=100000;timer.Tick+=(s,e)=>{code=8;Close();};timer.Start();
 }
 static bool allowed(string location){Uri url;return Uri.TryCreate(location,UriKind.Absolute,out url)&&url.Scheme=="https"&&(url.Host=="yandex.ru"||url.Host=="www.yandex.ru")&&url.AbsolutePath.TrimEnd('/')=="/internet";}
 async Task<string> Read(string js){
   if(!allowed(web.CoreWebView2.Source))return "";
   var json=await web.CoreWebView2.ExecuteScriptAsync(js);
   return new JavaScriptSerializer().Deserialize<string>(json)??"";
 }
 public static bool Store(string answer){
  var fields=answer.Split('|');if(fields.Length!=3)return false;
  var values=new string[3];
  for(int i=0;i<3;i++){
   Match m=Regex.Match(fields[i].Trim(),@"^([0-9]+(?:[.,][0-9]+)?)\s*(мс|[МГКк]?бит/с)$");
   if(!m.Success)return false;
   string unit=m.Groups[2].Value;
   if((i==2)!=(unit=="мс"))return false;
   double n=Double.Parse(m.Groups[1].Value.Replace(',','.'),CultureInfo.InvariantCulture);
   if(unit=="Гбит/с")n*=1000;else if(unit=="бит/с")n/=1000000;else if(unit=="кбит/с"||unit=="Кбит/с")n/=1000;
   if(n<0||n>1e6||(i<2&&n<=0))return false;
   values[i]=n.ToString("0.###",CultureInfo.InvariantCulture);
  }
  var temp=result+".tmp";
  File.WriteAllText(temp,string.Join(" ",values),Encoding.ASCII);
  if(File.Exists(result))File.Replace(temp,result,null);else File.Move(temp,result);
  return true;
 }
 async Task RunTest(){
  var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(dir,"WebView"),new CoreWebView2EnvironmentOptions(null,"ru-RU"));
  await web.EnsureCoreWebView2Async(env);
  var w=web.CoreWebView2;w.Settings.IsWebMessageEnabled=false;w.Settings.AreHostObjectsAllowed=false;
  w.NavigationStarting+=(s,e)=>{if(!allowed(e.Uri))e.Cancel=true;};
  w.NewWindowRequested+=(s,e)=>{e.Handled=true;};w.PermissionRequested+=(s,e)=>{e.State=CoreWebView2PermissionState.Deny;};
  w.DownloadStarting+=(s,e)=>{e.Cancel=true;};
  w.Navigate("https://yandex.ru/internet/");
  bool started=false;int ready=0;
  for(int i=0;i<160;i++){
    await Task.Delay(500);
    if(!started){
     if(i>38){code=2;return;}
     var step=await Read(@"(()=>{if(document.readyState!=='complete')return '';let b=Array.from(document.querySelectorAll('button')).find(n=>n.innerText.trim()==='Измерить'&&!n.disabled);if(!b)return '';b.click();return 'started'})()");
     started=step=="started";continue;
    }
    var answer=await Read(@"(()=>{if(!document.querySelector('.results__repeat-label'))return '';let entries=[...document.querySelectorAll('.speedometer__value-display__value')].filter(x=>x.getBoundingClientRect().width>0);let units=[...document.querySelectorAll('.speedometer__value-display__unit')].filter(x=>x.getBoundingClientRect().width>0);if(entries.length!==3||units.length!==3)return '';return entries.map((el,i)=>el.innerText.trim()+' '+units[i].innerText.trim()).join('|')})()");
    if(answer.Length==0){ready=0;continue;}
    if(++ready<3)continue;
    if(Store(answer)){code=0;return;}code=4;return;
  }
  code=3;
 }
}
