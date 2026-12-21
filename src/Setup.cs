using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
[assembly:AssemblyTitle("Luma Island Setup")]
[assembly:AssemblyVersion("1.0.6.0")]

static class Setup {
 static readonly bool Ru=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";
 static string Tr(string ru,string en){return Ru?ru:en;}

 const string VersionText="1.0.6";
#if SANDBOX
 const string Name="LumaIsland.SetupTest";
 static readonly bool Sandbox=true;
#else
 const string Name="LumaIsland";
 static readonly bool Sandbox=false;
#endif
 const string Key=@"Software\"+Name,Run=@"Software\Microsoft\Windows\CurrentVersion\Run",
  RemoveKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\"+Name;
 static readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",Name);
 static readonly string here=Assembly.GetExecutingAssembly().Location;
 static string Shortcut{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Luma Island.lnk");}}
 static readonly string[] Files={"Island.exe","IslandAssist.exe","IslandMeter.exe","Microsoft.Web.WebView2.WinForms.dll","Microsoft.Web.WebView2.Core.dll","WebView2Loader.dll","LICENSE","LICENSE.txt","NOTICE.txt","Unbounded.ttf","Unbounded-OFL.txt","Remove.exe"};
 static string Quote(string file){return "\""+file+"\"";}
 static string Current(){
  using(var k=Registry.CurrentUser.OpenSubKey(Key)){
   string dir=k==null?null:k.GetValue("Current") as string;
   return dir!=null&&System.Text.RegularExpressions.Regex.IsMatch(dir,@"^app-[0-9]+\.[0-9]+\.[0-9]+-[a-f0-9]{12}$")?Path.Combine(root,dir):null;
  }
 }
 static void Defaults(){
  using(var s=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("defaults")))
  using(var k=Registry.CurrentUser.CreateSubKey(Key+@"\Settings")){
   var values=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(s.ReadToEnd());
   foreach(var v in values)if(k.GetValue(v.Key)==null)k.SetValue(v.Key,v.Value);
  }
 }
 static void Stop(){
  if(Sandbox)return;
  try{using(var e=EventWaitHandle.OpenExisting(@"Local\LumaIsland.Exit"))e.Set();}catch(WaitHandleCannotBeOpenedException){}
  foreach(string name in new[]{"Island","IslandAssist","IslandMeter"})
  foreach(var p in Process.GetProcessesByName(name))using(p){
   try{
    if(!p.MainModule.FileName.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase))continue;
    if(!p.WaitForExit(12000))throw new IOException(Tr("Закройте Luma Island и дождитесь завершения замера интернета.","Close Luma Island and wait for the speed test to finish."));
   }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
  }
 }
 static void Start(string dir,bool recovery=false){
  if(Sandbox)return;
  var launch=new ProcessStartInfo(Path.Combine(dir,"Island.exe")){WorkingDirectory=dir,UseShellExecute=false};
  if(recovery)launch.EnvironmentVariables["LUMA_RECOVERY"]="1";
  using(var p=Process.Start(launch)){
   for(int i=0;i<60&&!p.WaitForExit(200);i++){
    p.Refresh();
    if(i>=9&&p.MainWindowHandle!=IntPtr.Zero&&Process.GetProcessesByName("IslandAssist").Any(x=>{using(x){try{return x.MainModule.FileName.Equals(Path.Combine(dir,"IslandAssist.exe"),StringComparison.OrdinalIgnoreCase);}catch{return false;}}}))return;
   }
   throw new IOException(Tr("Приложение не подтвердило запуск.","The app did not confirm startup."));
  }
 }
 static bool Autostart(){
  using(var k=Registry.CurrentUser.OpenSubKey(Sandbox?Key+@"\Run":Run))return k!=null&&k.GetValue(Name)!=null;
 }
 static void Register(string dir,bool boot){
  string exe=Path.Combine(dir,"Island.exe");
  using(var k=Registry.CurrentUser.CreateSubKey(Key)){k.SetValue("Current",Path.GetFileName(dir));}
  using(var k=Registry.CurrentUser.CreateSubKey(Sandbox?Key+@"\Run":Run)){
   if(boot)k.SetValue(Name,Quote(exe));else k.DeleteValue(Name,false);
  }
  using(var k=Registry.CurrentUser.CreateSubKey(RemoveKey)){
   k.SetValue("DisplayName",Sandbox?Name:"Luma Island");k.SetValue("DisplayVersion",Path.GetFileName(dir).Split('-')[1]);
   k.SetValue("InstallLocation",root);k.SetValue("DisplayIcon",Path.Combine(dir,"IslandAssist.exe"));
   k.SetValue("UninstallString",Quote(Path.Combine(dir,"Remove.exe"))+" /remove");
   k.SetValue("NoModify",1);k.SetValue("NoRepair",1);
  }
  if(!Sandbox)try{
   dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
   dynamic l=shell.CreateShortcut(Shortcut);l.TargetPath=exe;l.IconLocation=Path.Combine(dir,"IslandAssist.exe")+",0";l.WorkingDirectory=dir;l.Save();
  }catch{}
 }
 static void Forget(){
  using(var k=Registry.CurrentUser.CreateSubKey(Sandbox?Key+@"\Run":Run))k.DeleteValue(Name,false);
  using(var k=Registry.CurrentUser.CreateSubKey(Key))k.DeleteValue("Current",false);
  Registry.CurrentUser.DeleteSubKeyTree(RemoveKey,false);
  if(!Sandbox&&File.Exists(Shortcut))File.Delete(Shortcut);
 }
 static void Clean(string dir){
  if(!Directory.Exists(dir)||Path.GetDirectoryName(Path.GetFullPath(dir))!=root||!Path.GetFileName(dir).StartsWith("app-")||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return;
  foreach(var f in Files)File.Delete(Path.Combine(dir,f));
  if(!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
 }
 // Migrate defaults from the previous numbering scheme exactly once.
 static string UpgradeSongKey(string previous){
  if(previous==null)return null;
  string version=Path.GetFileName(previous).Split('-')[1];
  string oldKey=version=="1.9.3"?"M":version=="1.9.1"||version=="1.9.2"?"F9":null;
  if(oldKey==null)return null;
  using(var prefs=Registry.CurrentUser.OpenSubKey(Key+@"\Settings",true)){
   if(prefs==null||prefs.GetValue("Shortcuts.SongIdModifiers") as string!="ctrl_alt"||
      prefs.GetValue("Shortcuts.SongIdKey") as string!=oldKey)return null;
   prefs.SetValue("Shortcuts.SongIdKey","S");
   return oldKey;
  }
 }
 static void Install(bool boot,bool fail){
  var previous=Current();bool oldBoot=Autostart();
  var dir=Path.Combine(root,"app-"+VersionText+"-"+Guid.NewGuid().ToString("N").Substring(0,12));
  Directory.CreateDirectory(dir);bool switching=false,oldFont=false;string migrated=null;
  try{
   using(var zip=new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"),ZipArchiveMode.Read)){
    foreach(string name in Files.Where(n=>n!="Remove.exe")){
     var entry=zip.GetEntry(name);if(entry==null||entry.Length==0)throw new InvalidDataException(name);
     using(var src=entry.Open())using(var dst=new FileStream(Path.Combine(dir,name),FileMode.CreateNew))src.CopyTo(dst);
    }
   }
   File.Copy(here,Path.Combine(dir,"Remove.exe"));
   Defaults();Stop();switching=true;
   migrated=UpgradeSongKey(previous);
   // Migrate the original uncustomized theme once. Explicit clock selections win.
   if(previous!=null && (Path.GetFileName(previous).StartsWith("app-1.0.0-")||Path.GetFileName(previous).StartsWith("app-1.0.1-"))){
    using(var prefs=Registry.CurrentUser.OpenSubKey(Key+@"\Settings",true))
    using(var opts=Registry.CurrentUser.OpenSubKey(Key+@"\Options")){
     if((opts==null||opts.GetValue("ClockCharacter")==null)&&prefs.GetValue("Themes.FontFamily") as string=="Segoe UI"){
      oldFont=true;prefs.SetValue("Themes.FontFamily","Unbounded");
     }
    }
   }
   Start(dir);
   Register(dir,boot);
   if(fail)throw new IOException("Rollback test");
  }catch{
   if(switching){
    Stop();
    if(oldFont)using(var prefs=Registry.CurrentUser.CreateSubKey(Key+@"\Settings"))prefs.SetValue("Themes.FontFamily","Segoe UI");
    if(migrated!=null)using(var prefs=Registry.CurrentUser.CreateSubKey(Key+@"\Settings"))prefs.SetValue("Shortcuts.SongIdKey",migrated);
    if(previous!=null){Register(previous,oldBoot);Start(previous,true);}else Forget();
   }
   Clean(dir);throw;
  }
  if(previous!=null)try{Clean(previous);}catch(IOException){}
 }
 static void Remove(){
  Stop();if(!Directory.Exists(root)){Forget();return;}
  foreach(var dir in Directory.GetDirectories(root,"app-*"))Clean(dir);
  if(!Directory.EnumerateFileSystemEntries(root).Any())Directory.Delete(root);
  Forget();
 }
 static bool Prompt(ref bool boot){
  using(var f=new Form{Icon=Icon.ExtractAssociatedIcon(here),Text=Tr("Установка Luma Island","Install Luma Island"),StartPosition=FormStartPosition.CenterScreen,ClientSize=new Size(532,425),AutoScaleMode=AutoScaleMode.Dpi,
     FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,BackColor=Color.FromArgb(23,26,36),ForeColor=Color.White,Font=new Font("Segoe UI",10)}){
   f.Controls.Add(new Label{Text="Luma Island   1.0.6",Bounds=new Rectangle(26,18,490,54),Font=new Font("Segoe UI Semibold",23)});
   f.Controls.Add(new Label{Bounds=new Rectangle(30,85,470,206),Text=Tr("Для текущего пользователя Windows x64. Параметры сохраняются при обновлении. Настройки на последней странице островка.\r\n\r\nПрограмма проверяет подписанные обновления на GitHub. Для погоды по умолчанию используется IP. Можно задать город в параметрах.\r\n\r\nДля замера скорости нужен WebView2. Телефоны, плееры и Wave Link подключаются отдельно. Маршрутизация звука останется прежней.","For the current Windows x64 user. Updates preserve settings. Find settings on the last page.\r\n\r\nThe app checks GitHub for signed updates. Weather uses IP by default. Choose a city in Settings.\r\n\r\nSpeed tests require WebView2. Phones, players and Wave Link are optional. Audio routing stays unchanged.")});
   var startup=new CheckBox{Text=Tr("Запускать с Windows","Start with Windows"),Checked=boot,Bounds=new Rectangle(30,297,355,32)};
   var ok=new Button{Text=Current()==null?Tr("Установить","Install"):Tr("Обновить","Update"),Bounds=new Rectangle(300,359,202,42),DialogResult=DialogResult.OK,BackColor=Color.FromArgb(173,219,255),ForeColor=Color.Black,FlatStyle=FlatStyle.Flat};
   var cancel=new Button{Text=Tr("Отмена","Cancel"),Bounds=new Rectangle(30,359,119,42),DialogResult=DialogResult.Cancel,FlatStyle=FlatStyle.Flat};
   f.Controls.AddRange(new Control[]{startup,ok,cancel});f.CancelButton=cancel;f.AcceptButton=ok;
   if(f.ShowDialog()!=DialogResult.OK)return false;boot=startup.Checked;return true;
  }
 }
 [STAThread]static int Main(string[] args){
  Application.EnableVisualStyles();
  string command=args.Length>0?args[0]:"";
  try{
   if(!Environment.Is64BitOperatingSystem||Environment.OSVersion.Platform!=PlatformID.Win32NT)throw new PlatformNotSupportedException(Tr("Нужна Windows x64.","Windows x64 is required."));
   if(command=="/remove"&&!Sandbox){
    if(MessageBox.Show(Tr("Закрыть и удалить Luma Island? Личные настройки сохранятся.","Quit and uninstall Luma Island? Your preferences will be retained."),"Luma Island",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 0;
    string copy=Path.Combine(Path.GetTempPath(),"Luma-Remove-"+Guid.NewGuid().ToString("N")+".exe");
    File.Copy(here,copy);Process.Start(copy,"/finish "+Process.GetCurrentProcess().Id);return 0;
   }
   if(command=="/finish"&&args.Length==2){try{using(var p=Process.GetProcessById(int.Parse(args[1])))p.WaitForExit(5000);}catch(ArgumentException){}}
   bool created;
   using(var mutex=new Mutex(true,@"Local\"+Name+".Setup",out created)){
    if(!created)return 2;
    if(command=="/finish"||command=="/remove"){Remove();return 0;}
    bool boot=Current()==null||Autostart();
    if(command=="/update"&&(args.Length!=2||args[1]!=VersionText||Current()==null||Version.Parse(Path.GetFileName(Current()).Split('-')[1])>=Version.Parse(VersionText)))throw new InvalidDataException(Tr("Версия установщика не подходит.","Incompatible installer version."));
    if(command==""&&!Prompt(ref boot))return 0;
    Install(boot,Sandbox&&command=="/fail");
    if(command=="")MessageBox.Show(Tr("Готово. Настройки на последней странице островка. Автозапуск и выход в трее.","Done. Find settings on the last page. Use the tray to manage startup or quit."),"Luma Island");
   }
   return 0;
  }catch(Exception ex){
   if(!Sandbox&&command!="/quiet")MessageBox.Show(Tr("Не удалось выполнить операцию. ","Operation failed. ")+ex.Message,"Luma Island");
   return 1;
  }
 }
}


