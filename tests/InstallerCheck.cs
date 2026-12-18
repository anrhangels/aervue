using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Aervue;
class InstallerCheck {
 [STAThread] static void Main(){
  Application.EnableVisualStyles();
  var f=new Launcher(true);
  string log=Path.GetFullPath("tests/installer.log");
  f.Shown+=async(s,e)=>{
   try{
    await (Task)typeof(Launcher).GetMethod("Repair",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,null);
    string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime");
    bool ok=File.Exists(Path.Combine(dir,"ffmpeg.exe"))&&File.Exists(Path.Combine(dir,"ffplay.exe"))&&File.Exists(Path.Combine(dir,"FFmpeg-LICENSE.txt"));
    var label=(Label)typeof(Launcher).GetField("detail",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
    File.WriteAllText(log,(ok?"PASS ":"FAIL ")+label.Text);
   }catch(Exception ex){File.WriteAllText(log,"FAIL "+ex);}
   f.Close();
  };
  Application.Run(f);
 }
}

