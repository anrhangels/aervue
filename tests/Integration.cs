using System;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;
using Aervue;
class Integration {
 static Launcher host,client;
 static Process pattern;
 static string log;
 static int stage,retries;static DateTime since=DateTime.UtcNow;
 static object Get(Launcher f,string name){return typeof(Launcher).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
 static void Call(Launcher f,string name,params object[] args){typeof(Launcher).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,args);}
 static void Record(string line){File.AppendAllText(log,DateTime.Now.ToString("HH:mm:ss")+" "+line+Environment.NewLine);}
 static void Finish(bool pass){Record(pass?"PASS":"FAIL");Call(client,"StopSession");Call(host,"StopSession");client.Close();host.Close();try{pattern.Kill();}catch{}Application.Exit();}
 [STAThread] static void Main(string[] args){
  string preset=args.Length>0?args[0]:"720p"; string rate=args.Length>1?args[1]:"30"; log=Path.GetFullPath("tests/integration-"+preset+"-"+rate+".log");File.WriteAllText(log,"");
  Application.EnableVisualStyles();
  pattern=Process.Start(Path.GetFullPath("tests/Pattern.exe"));pattern.WaitForInputIdle(10000);
  host=new Launcher(true);client=new Launcher(false);host.Show();client.Show();
  var windows=(ComboBox)Get(host,"windows");Call(host,"RefreshWindows");foreach(Target item in windows.Items)if(item.Title.Contains("Aervue Local Test Pattern"))windows.SelectedItem=item;
  Call(host,"SelectWindow");IntPtr preview=(IntPtr)Get(host,"thumbnail");System.Drawing.Size previewSize;int previewResult=Native.DwmQueryThumbnailSourceSize(preview,out previewSize);Record("DWM preview: result="+previewResult+" size="+previewSize);if(previewResult!=0||previewSize.Width<1){Finish(false);return;}if(((Target)Get(host,"selected")).Title!="Aervue Local Test Pattern"){Record("Pattern missing");Finish(false);return;}
  ((ComboBox)Get(host,"res")).SelectedItem=preset;((ComboBox)Get(host,"fps")).SelectedItem=rate;((NumericUpDown)Get(host,"bitrate")).Value=6;
  ((TextBox)Get(client,"address")).Text="127.0.0.1";((TextBox)Get(client,"profile")).Text="Integration";((ComboBox)Get(client,"decoder")).SelectedIndex=args.Length>2?1:0;
  using(var hb=new System.Drawing.Bitmap(host.Width,host.Height)){host.DrawToBitmap(hb,host.ClientRectangle);hb.Save("tests/host-preview.png");}using(var cb=new System.Drawing.Bitmap(client.Width,client.Height)){client.DrawToBitmap(cb,client.ClientRectangle);cb.Save("tests/client-preview.png");}Call(client,"Navigate",true);if(!((Control)Get(client,"components")).Visible)throw new Exception("Components page hidden");using(var cb=new System.Drawing.Bitmap(client.Width,client.Height)){client.DrawToBitmap(cb,client.ClientRectangle);cb.Save("tests/components-preview.png");}int expanded=((Control)Get(client,"sidebar")).Width;Call(client,"ToggleSidebar");if(((Control)Get(client,"sidebar")).Width>=expanded)throw new Exception("Sidebar did not collapse");using(var cb=new System.Drawing.Bitmap(client.Width,client.Height)){client.DrawToBitmap(cb,client.ClientRectangle);cb.Save("tests/sidebar-collapsed.png");}Call(client,"ToggleSidebar");Call(client,"Navigate",false);Record("Components navigation and collapse: PASS");Call(host,"StartHost");stage=-1;Record("Host started, waiting for mutual UDP discovery");
  var timer=new Timer{Interval=500};timer.Tick+=(s,e)=>{
   try{
    if((DateTime.UtcNow-since).TotalSeconds>38){Record("timeout stage "+stage+" host="+((Label)Get(host,"state")).Text+" client="+((Label)Get(client,"state")).Text+" host-error="+Get(host,"lastMedia")+" client-error="+Get(client,"lastMedia"));timer.Stop();Finish(false);return;}
    if(stage==-1){
     var hostPeers=(System.Collections.IDictionary)Get(host,"peers");var clientPeers=(System.Collections.IDictionary)Get(client,"peers");
     var found=(ComboBox)Get(client,"discoveredHosts");
     if(hostPeers.Count>0&&clientPeers.Count>0&&found.Items.Count>0&&found.Items[0] is DiscoveredPeer){
      foreach(object item in found.Items){var peer=item as DiscoveredPeer;if(peer!=null&&peer.Address.Equals(System.Net.IPAddress.Loopback)&&peer.Ready){found.SelectedItem=peer;break;}}
      var selectedPeer=found.SelectedItem as DiscoveredPeer;if(selectedPeer==null||!selectedPeer.Ready)return;
      Call(client,"SelectDiscovered");if(((TextBox)Get(client,"address")).Text!=selectedPeer.Address.ToString())throw new Exception("Discovered IP not applied");
      Record("Mutual discovery: Host sees "+hostPeers.Count+" client addresses, Client sees "+clientPeers.Count+" host addresses; "+found.Items.Count+" unique Host; selected "+selectedPeer.Address);if(found.Items.Count!=1)throw new Exception("Duplicate Host entries");
      using(var cb=new System.Drawing.Bitmap(client.Width,client.Height)){client.DrawToBitmap(cb,client.ClientRectangle);cb.Save("tests/discovery-preview.png");}
      Call(client,"StartClient");stage=0;since=DateTime.UtcNow;
     }
    }
    if(stage==0&&((Button)Get(host,"accept")).Enabled){Record("Pending approval; no media before approval: "+(Get(host,"media")==null));Call(host,"Respond",true);stage=1;since=DateTime.UtcNow;}
    if(stage==1){
     if(((Button)Get(host,"accept")).Enabled&&retries<2){retries++;Record("Re-approval during player recovery");Call(host,"Respond",true);}

     var encoder=Get(host,"media") as Process;var player=Get(client,"media") as Process;
     if(encoder!=null&&player!=null&&!encoder.HasExited&&!player.HasExited&&((string)Get(host,"mediaStats")).StartsWith("fps=")){
      player.Refresh();
      if(player.MainWindowHandle!=IntPtr.Zero){
       Record("Encoder active "+Get(host,"mediaStats")+"; player window "+player.MainWindowHandle+"; "+Get(client,"lastMedia"));
       Call(host,"DisconnectPeer");stage=2;since=DateTime.UtcNow;
      }
     }
    }
    if(stage==2&&((Button)Get(host,"accept")).Enabled){Record("Reconnect requested fresh approval");Call(host,"Respond",false);stage=3;since=DateTime.UtcNow;}
    if(stage==3&&!(bool)Get(client,"running")){Record("Denial stopped client");((NumericUpDown)Get(client,"ram")).Value=64;((NumericUpDown)Get(client,"cpu")).Value=5;Call(client,"StartStress");stage=4;since=DateTime.UtcNow;}
    if(stage==4&&(DateTime.UtcNow-since).TotalSeconds>3){Call(client,"StopStress");stage=5;since=DateTime.UtcNow;}
    if(stage==5&&((System.Threading.Tasks.Task)Get(client,"stressTask")).IsCompleted){Record("Stress stopped");timer.Stop();Finish(true);}
   }catch(Exception ex){Record(ex.ToString());timer.Stop();Finish(false);}
  };
  timer.Start();Application.Run();
 }
}


