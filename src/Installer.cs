using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Aervue {
static class SetupEngine {
 public const string Version="1.1.0";
 const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Aervue";
 public static string DefaultDirectory {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Aervue","app");}}
 public static string[] SharedFiles={"runtime/ffmpeg.exe","runtime/ffplay.exe","runtime/FFmpeg-LICENSE.txt","README.md","TEST_REPORT.md","Aervue.Uninstall.exe"};
 public static void CheckRunning(string directory){
  foreach(string name in new[]{"Aervue.Host","Aervue.Client"})
   foreach(Process process in Process.GetProcessesByName(name))using(process){
    try{if(String.Equals(Path.GetDirectoryName(process.MainModule.FileName),directory.TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))throw new IOException("Закройте "+name+" перед обновлением.");}
    catch(System.ComponentModel.Win32Exception){}
   }
 }
 public static string Install(string directory,bool host,bool client,bool desktop,bool integrate,IProgress<int> progress,CancellationToken cancel){
  if(!host&&!client)throw new InvalidOperationException("Выберите Host или Client.");
  directory=Path.GetFullPath(directory);CheckRunning(directory);
  string parent=Path.GetDirectoryName(directory);
  if(String.IsNullOrEmpty(parent))throw new IOException("Выберите отдельную папку Aervue.");
  Directory.CreateDirectory(parent);
  string stage=Path.Combine(parent,".aervue-setup-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(stage);
  var files=new List<string>(SharedFiles);
  if(host)files.Add("Aervue.Host.exe");if(client)files.Add("Aervue.Client.exe");
  var committed=new List<string>();var temporary=new List<string>();var backups=new HashSet<string>();
  try{
   using(Stream payload=Assembly.GetExecutingAssembly().GetManifestResourceStream("Aervue.Payload.zip")){
    if(payload==null)throw new IOException("Пакет установки отсутствует.");
    using(var zip=new ZipArchive(payload,ZipArchiveMode.Read,false)){
     bool embedded=zip.GetEntry("runtime/ffmpeg.exe")!=null;
     long total=0;foreach(string file in files){
      var e=zip.GetEntry(file);if(e==null&&!file.StartsWith("runtime/"))throw new IOException("В пакете отсутствует "+file);
      if(e!=null)total+=e.Length;
     }
     long done=0;byte[] buffer=new byte[1024*1024];
     foreach(string file in files){
      var entry=zip.GetEntry(file);if(entry==null)continue;cancel.ThrowIfCancellationRequested();
      string target=Path.Combine(stage,file.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(target));
      using(Stream input=entry.Open())using(var output=File.Create(target)){
       int count;while((count=input.Read(buffer,0,buffer.Length))>0){cancel.ThrowIfCancellationRequested();output.Write(buffer,0,count);done+=count;progress.Report((int)(done*(embedded?80:8)/Math.Max(1,total)));}
      }
     }
     if(!embedded)DownloadRuntime(stage,progress,cancel);
    }
   }
   cancel.ThrowIfCancellationRequested();
   Directory.CreateDirectory(directory);
   int index=0;
   foreach(string file in files){
    string relative=file.Replace('/',Path.DirectorySeparatorChar);
    string destination=Path.Combine(directory,relative),source=Path.Combine(stage,relative);
    Directory.CreateDirectory(Path.GetDirectoryName(destination));
    string pending=destination+".aervue-"+Guid.NewGuid().ToString("N");
    temporary.Add(pending);File.Copy(source,pending);
    string backup=Path.Combine(stage,"backup",relative);Directory.CreateDirectory(Path.GetDirectoryName(backup));
    if(File.Exists(destination)){File.Replace(pending,destination,backup,true);backups.Add(file);}
    else File.Move(pending,destination);
    committed.Add(file);progress.Report(80+(++index*18/files.Count));
   }
  }catch{
   for(int i=committed.Count-1;i>=0;i--){
    string file=committed[i],relative=file.Replace('/',Path.DirectorySeparatorChar),destination=Path.Combine(directory,relative);
    try{if(backups.Contains(file))File.Copy(Path.Combine(stage,"backup",relative),destination,true);else File.Delete(destination);}catch{}
   }
   throw;
  }finally{
   foreach(string file in temporary)try{File.Delete(file);}catch{}
   try{Directory.Delete(stage,true);}catch{}
  }
  string warning="";
  if(integrate){
   try{Register(directory);}catch(Exception ex){warning="Не удалось зарегистрировать удаление: "+ex.Message;}
   try{AddShortcuts(directory,desktop);}catch(Exception ex){warning+=" Не удалось создать ярлыки: "+ex.Message;}
  }
  progress.Report(100);return warning.Trim();
 }
 public static bool EmbeddedRuntime(){
  using(Stream payload=Assembly.GetExecutingAssembly().GetManifestResourceStream("Aervue.Payload.zip")){
   if(payload==null)return false;using(var zip=new ZipArchive(payload,ZipArchiveMode.Read))return zip.GetEntry("runtime/ffmpeg.exe")!=null;
  }
 }
 static void DownloadRuntime(string stage,IProgress<int> progress,CancellationToken cancel){
  const string url="https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-12-18-12-47/ffmpeg-N-130238-gbd505dec27-win64-gpl.zip";
  const string expected="053c0fc56bb5184ec3b19a689de628e89557b006759fe9ccf449f5e885ca7bc8";
  string archive=Path.Combine(stage,"runtime-download.zip");
  ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;
  var request=(HttpWebRequest)WebRequest.Create(url);request.UserAgent="Aervue Setup";request.Timeout=20000;request.ReadWriteTimeout=20000;
  byte[] buffer=new byte[1024*1024];
  using(var response=request.GetResponse())using(var source=response.GetResponseStream())using(var output=File.Create(archive)){
   long done=0,total=Math.Max(1,response.ContentLength);int count;
   while((count=source.Read(buffer,0,buffer.Length))>0){cancel.ThrowIfCancellationRequested();output.Write(buffer,0,count);done+=count;progress.Report(8+(int)Math.Min(57,done*57/total));}
  }
  using(var sha=SHA256.Create())using(var source=File.OpenRead(archive)){
   string actual=BitConverter.ToString(sha.ComputeHash(source)).Replace("-","").ToLowerInvariant();
   if(actual!=expected)throw new IOException("SHA-256 архива FFmpeg не совпадает.");
  }
  Directory.CreateDirectory(Path.Combine(stage,"runtime"));
  using(var zip=ZipFile.OpenRead(archive)){
   var names=new Dictionary<string,string>{{"/bin/ffmpeg.exe","ffmpeg.exe"},{"/bin/ffplay.exe","ffplay.exe"},{"/LICENSE.txt","FFmpeg-LICENSE.txt"}};
   int index=0;
   foreach(var pair in names){
    ZipArchiveEntry entry=null;
    foreach(var candidate in zip.Entries)if(candidate.FullName.EndsWith(pair.Key,StringComparison.OrdinalIgnoreCase)){entry=candidate;break;}
    if(entry==null)throw new IOException("Компонент "+pair.Value+" отсутствует.");
    using(var source=entry.Open())using(var output=File.Create(Path.Combine(stage,"runtime",pair.Value))){
     int count;while((count=source.Read(buffer,0,buffer.Length))>0){cancel.ThrowIfCancellationRequested();output.Write(buffer,0,count);}
    }
    progress.Report(65+(++index*15/names.Count));
   }
  }
 }
 static void Register(string directory){
  using(var key=Registry.CurrentUser.CreateSubKey(UninstallKey)){
   key.SetValue("DisplayName","Aervue");key.SetValue("DisplayVersion",Version);key.SetValue("Publisher","Aervue");
   key.SetValue("InstallLocation",directory);key.SetValue("UninstallString","\""+Path.Combine(directory,"Aervue.Uninstall.exe")+"\"");
   key.SetValue("DisplayIcon",File.Exists(Path.Combine(directory,"Aervue.Client.exe"))?Path.Combine(directory,"Aervue.Client.exe"):Path.Combine(directory,"Aervue.Host.exe"));
   key.SetValue("NoModify",1,RegistryValueKind.DWord);key.SetValue("NoRepair",1,RegistryValueKind.DWord);
  }
 }
 static void Shortcut(string file,string target){
  Directory.CreateDirectory(Path.GetDirectoryName(file));
  Type type=Type.GetTypeFromProgID("WScript.Shell");if(type==null)throw new IOException("Windows Shell недоступен.");
  dynamic shell=Activator.CreateInstance(type);dynamic shortcut=shell.CreateShortcut(file);
  shortcut.TargetPath=target;shortcut.WorkingDirectory=Path.GetDirectoryName(target);shortcut.IconLocation=target+",0";shortcut.Save();
  Marshal.FinalReleaseComObject(shortcut);Marshal.FinalReleaseComObject(shell);
 }
 static void AddShortcuts(string directory,bool desktop){
  foreach(string role in new[]{"Host","Client"}){
   string exe=Path.Combine(directory,"Aervue."+role+".exe");
   if(!File.Exists(exe))continue;
   Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Aervue","Aervue "+role+".lnk"),exe);
   if(desktop)Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Aervue "+role+".lnk"),exe);
  }
 }
 public static void Uninstall(string directory){
  directory=Path.GetFullPath(directory);CheckRunning(directory);
  foreach(string file in new[]{"Aervue.Host.exe","Aervue.Client.exe","runtime/ffmpeg.exe","runtime/ffplay.exe","runtime/FFmpeg-LICENSE.txt","README.md","TEST_REPORT.md"}){
   string destination=Path.Combine(directory,file.Replace('/',Path.DirectorySeparatorChar));if(File.Exists(destination))File.Delete(destination);
  }
  string runtime=Path.Combine(directory,"runtime");if(Directory.Exists(runtime)&&Directory.GetFileSystemEntries(runtime).Length==0)Directory.Delete(runtime);
  foreach(string role in new[]{"Host","Client"}){
   foreach(string link in new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Aervue","Aervue "+role+".lnk"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"Aervue "+role+".lnk")}){
    if(File.Exists(link))File.Delete(link);
   }
  }
  string menu=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Aervue");if(Directory.Exists(menu)&&Directory.GetFileSystemEntries(menu).Length==0)Directory.Delete(menu);
  Registry.CurrentUser.DeleteSubKeyTree(UninstallKey,false);
 }
}
sealed class SetupWindow:Form {
 readonly Color background=Color.FromArgb(13,13,13),field=Color.FromArgb(28,27,26),accent=Color.FromArgb(210,201,187),ink=Color.FromArgb(232,225,215),muted=Color.FromArgb(163,157,148);
 readonly DarkCheckBox host=new DarkCheckBox(),client=new DarkCheckBox(),desktop=new DarkCheckBox();
 readonly TextBox folder=new TextBox();
 readonly Panel track=new Panel(),fill=new Panel();
 readonly Label status=new Label();
 Button install,cancel,browse,close;bool busy,completed;readonly bool offline=SetupEngine.EmbeddedRuntime();CancellationTokenSource cancellation;
 public SetupWindow(string preset){
  Text="Aervue Setup";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  Font=new Font("Segoe UI",10);ForeColor=ink;BackColor=background;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(604,425);
  var mark=new PictureBox{Location=new Point(20,20),Size=new Size(56,56),SizeMode=PictureBoxSizeMode.Zoom,Image=BrandMark.Draw(192,accent,Color.Transparent)};Controls.Add(mark);
  var title=new Label{Text="AERVUE",Font=new Font("Segoe UI Semibold",23,FontStyle.Bold),Location=new Point(90,14),AutoSize=true};Controls.Add(title);
  var sub=new Label{Text="// SETUP  ·  WINDOWS x64  ·  "+SetupEngine.Version,Font=new Font("Consolas",9),ForeColor=muted,Location=new Point(92,59),AutoSize=true};Controls.Add(sub);
  close=ButtonAt(this,"×",558,16,30,false,26);close.Click+=(s,e)=>Close();
  var min=ButtonAt(this,"—",522,16,30,false,26);min.Click+=(s,e)=>WindowState=FormWindowState.Minimized;
  MouseDown+=(s,e)=>Drag(e);mark.MouseDown+=(s,e)=>Drag(e);title.MouseDown+=(s,e)=>Drag(e);sub.MouseDown+=(s,e)=>Drag(e);
  var section=new Section("УСТАНОВКА / LOCAL"){Location=new Point(18,96),Size=new Size(568,248)};Controls.Add(section);
  ConfigureCheck(host,section,"Host",15,28,220,preset!="client");
  ConfigureCheck(client,section,"Client",280,28,220,preset!="host");
  LabelAt(section,"Передача игрового окна",35,57,225);LabelAt(section,"Просмотр видеопотока",300,57,225);
  LabelAt(section,"Папка приложения",15,91,525);
  folder.Text=SetupEngine.DefaultDirectory;folder.BackColor=field;folder.ForeColor=ink;folder.BorderStyle=BorderStyle.FixedSingle;folder.SetBounds(15,116,407,27);section.Controls.Add(folder);
  browse=ButtonAt(section,"Изменить",432,111,120,false,34);browse.Click+=(s,e)=>{using(var dialog=new FolderBrowserDialog{Description="Выберите папку Aervue",SelectedPath=folder.Text})if(dialog.ShowDialog()==DialogResult.OK)folder.Text=dialog.SelectedPath;};
  ConfigureCheck(desktop,section,"Создать ярлыки на рабочем столе",15,158,500,true);
  install=ButtonAt(section,"Установить",15,198,260,true,34);install.Click+=async(s,e)=>await BeginInstall();
  cancel=ButtonAt(section,"Отмена",285,198,130,false,34);cancel.Click+=(s,e)=>{if(busy)cancellation.Cancel();else Close();};
  track.BackColor=field;track.SetBounds(18,364,568,7);Controls.Add(track);fill.BackColor=accent;fill.Dock=DockStyle.Left;fill.Width=0;track.Controls.Add(fill);
  status.Text=offline?"Готов к установке · компоненты включены":"Готов к установке · компоненты загрузятся автоматически";status.ForeColor=muted;status.AutoEllipsis=true;status.SetBounds(18,383,568,25);Controls.Add(status);
  FormClosing+=(s,e)=>{if(busy){e.Cancel=true;cancellation.Cancel();status.Text="Отмена установки…";}};
 }
 [DllImport("user32.dll")] static extern bool ReleaseCapture();
 [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
 void Drag(MouseEventArgs e){if(e.Button==MouseButtons.Left){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}}
 void ConfigureCheck(DarkCheckBox box,Control parent,string text,int x,int y,int width,bool value){box.Text=text;box.Accent=accent;box.ForeColor=ink;box.Checked=value;box.SetBounds(x,y,width,25);parent.Controls.Add(box);}
 void LabelAt(Control p,string text,int x,int y,int width){var l=new Label{Text=text,ForeColor=muted,AutoEllipsis=true};l.SetBounds(x,y,width,23);p.Controls.Add(l);}
 Button ButtonAt(Control p,string text,int x,int y,int w,bool primary,int height){var b=new DarkButton{Text=text,FlatStyle=FlatStyle.Flat,BackColor=primary?accent:field,ForeColor=primary?background:ink,Font=new Font("Segoe UI",10,primary?FontStyle.Bold:FontStyle.Regular),Cursor=Cursors.Hand};b.SetBounds(x,y,w,height);p.Controls.Add(b);return b;}
 async Task BeginInstall(){
  if(completed){string exe=Path.Combine(folder.Text,client.Checked?"Aervue.Client.exe":"Aervue.Host.exe");if(File.Exists(exe))Process.Start(exe);Close();return;}
  if(busy)return;if(!host.Checked&&!client.Checked){status.Text="Выберите хотя бы одно приложение.";return;}
  busy=true;cancellation=new CancellationTokenSource();host.Enabled=client.Enabled=desktop.Enabled=folder.Enabled=browse.Enabled=install.Enabled=false;
  bool h=host.Checked,c=client.Checked,d=desktop.Checked;string root=folder.Text;
  var progress=new Progress<int>(value=>{fill.Width=(int)(track.Width*value/100.0);status.Text=value<65&&!offline?"Загрузка компонентов · "+value+"%":value<80?"Распаковка компонентов · "+value+"%":"Установка приложений · "+value+"%";});
  try{
   string warning=await Task.Run(()=>SetupEngine.Install(root,h,c,d,true,progress,cancellation.Token));
   completed=true;fill.Width=track.Width;status.Text=String.IsNullOrEmpty(warning)?"Aervue установлен. Готово.":warning;install.Text=c?"Запустить Client":"Запустить Host";cancel.Text="Закрыть";
  }catch(OperationCanceledException){status.Text="Установка отменена.";fill.Width=0;}
  catch(Exception ex){status.Text="Ошибка: "+ex.Message;fill.Width=0;}
  finally{busy=false;cancellation.Dispose();install.Enabled=true;if(!completed)host.Enabled=client.Enabled=desktop.Enabled=folder.Enabled=browse.Enabled=true;}
 }
}
static class SetupProgram {
 sealed class NullProgress:IProgress<int>{public void Report(int value){}}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  string preset=Assembly.GetExecutingAssembly().GetName().Name.IndexOf("Host",StringComparison.OrdinalIgnoreCase)>=0?"host":Assembly.GetExecutingAssembly().GetName().Name.IndexOf("Client",StringComparison.OrdinalIgnoreCase)>=0?"client":"both";
  if(args.Length>=2&&args[0]=="--selftest"){
   try{string mode=args.Length>=3?args[2]:preset;SetupEngine.Install(args[1],mode!="client",mode!="host",false,false,new NullProgress(),CancellationToken.None);File.WriteAllText(Path.Combine(args[1],"setup-test.log"),"PASS");return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
  }
  if(args.Length>=2&&args[0]=="--preview"){
   var preview=new SetupWindow(preset);preview.Show();Application.DoEvents();using(var b=new Bitmap(preview.Width,preview.Height)){preview.DrawToBitmap(b,preview.ClientRectangle);b.Save(args[1]);}preview.Close();return 0;
  }
  Application.Run(new SetupWindow(preset));return 0;
 }
}
static class UninstallProgram {
 [STAThread] static void Main(){
  Application.EnableVisualStyles();string directory=AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
  if(MessageBox.Show("Удалить приложения и компоненты Aervue? Настройки профиля сохранятся.","Aervue",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  try{
   SetupEngine.Uninstall(directory);MessageBox.Show("Aervue удалён. Настройки профиля сохранены.","Aervue",MessageBoxButtons.OK,MessageBoxIcon.Information);
   // The executable can be removed only after this process exits. Delete exactly the known file.
   string exe=Application.ExecutablePath;int pid=Process.GetCurrentProcess().Id;
   Func<string,string> quote=value=>"'"+value.Replace("'","''")+"'";
   string script="Wait-Process -Id "+pid+" -ErrorAction SilentlyContinue; Remove-Item -LiteralPath "+quote(exe)+" -Force -ErrorAction SilentlyContinue; if((Get-ChildItem -LiteralPath "+quote(directory)+" -Force -ErrorAction SilentlyContinue|Measure-Object).Count -eq 0){Remove-Item -LiteralPath "+quote(directory)+" -ErrorAction SilentlyContinue}";
   Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe"),"-NoProfile -EncodedCommand "+Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script))){UseShellExecute=false,CreateNoWindow=true});
  }catch(Exception ex){MessageBox.Show(ex.Message,"Aervue",MessageBoxButtons.OK,MessageBoxIcon.Error);}
 }
}
}