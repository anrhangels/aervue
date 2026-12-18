using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Aervue;
static class ComboAudit {
 static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Invoke(object target,string method,params object[] args){target.GetType().GetMethod(method,Flags).Invoke(target,args);}
 static object Field(object target,string field){return target.GetType().GetField(field,Flags).GetValue(target);}
 static void AssertDarkFrame(Control box,string label){
  using(var image=new Bitmap(box.Width,box.Height)){
   box.DrawToBitmap(image,box.ClientRectangle);
   foreach(var p in new[]{new Point(0,0),new Point(box.Width-1,0),new Point(0,box.Height-1),new Point(box.Width-1,box.Height-1),new Point(box.Width/2,0),new Point(box.Width/2,box.Height-1)}){
    var color=image.GetPixel(p.X,p.Y);
    if(color.R>170||color.G>170||color.B>170)throw new Exception(label+" bright border at "+p+": "+color);
   }
   image.Save("tests/combo-"+label+".png");
  }
 }
 [STAThread] static int Main(){
  Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);Application.EnableVisualStyles();
  int tests=0;
  try{
   foreach(bool isHost in new[]{true,false}){
    var launcher=new Launcher(isHost);launcher.Show();Application.DoEvents();
    foreach(string field in isHost?new[]{"windows","res","fps","codec"}:new[]{"discoveredHosts","appearance","decoder"}){
     var combo=(DarkCombo)Field(launcher,field);if(combo.Items.Count==0){combo.Items.Add("Test");combo.SelectedIndex=0;}
     string label=(isHost?"host-":"client-")+field;
     AssertDarkFrame(combo,label+"-idle");
     for(int i=0;i<5;i++){Invoke(combo,"OnMouseEnter",EventArgs.Empty);combo.Refresh();AssertDarkFrame(combo,label+"-hover");Invoke(combo,"OnMouseLeave",EventArgs.Empty);combo.Refresh();}
     Invoke(combo,"OpenPopup");Application.DoEvents();
     var popup=(Form)Field(combo,"popup");
     if(!combo.DroppedDown||popup==null)throw new Exception(label+" popup did not open.");
     using(var picture=new Bitmap(popup.Width,popup.Height)){popup.DrawToBitmap(picture,popup.ClientRectangle);picture.Save("tests/combo-"+label+"-popup.png");}
     var list=popup.Controls[0];
     int selected=combo.SelectedIndex;int expected=Math.Min(combo.Items.Count-1,Math.Max(0,selected+1));
     bool fired=false;EventHandler check=(s,e)=>fired=true;combo.SelectionChangeCommitted+=check;
     Invoke(list,"OnKeyDown",new KeyEventArgs(Keys.Down));Invoke(list,"OnKeyDown",new KeyEventArgs(Keys.Enter));Application.DoEvents();
     if(!fired||combo.SelectedIndex!=expected||combo.DroppedDown)throw new Exception(label+" selection/keyboard did not commit correctly.");
     combo.SelectionChangeCommitted-=check;tests++;
    }
    foreach(string field in isHost?new[]{"bitrate"}:new[]{"ram","cpu"}){
     var number=(DarkNumber)Field(launcher,field);string label=(isHost?"host-":"client-")+field;
     AssertDarkFrame(number,label+"-idle");decimal previous=number.Value;
     Invoke(number,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,number.Width-4,3,0));number.Refresh();AssertDarkFrame(number,label+"-hover");
     Invoke(number,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,number.Width-4,3,0));
     if(number.Value!=Math.Min(number.Maximum,previous+number.Increment))throw new Exception(label+" up arrow failed");
     number.Value=previous;tests++;
    }
    launcher.Close();launcher.Dispose();Application.DoEvents();
   }
   File.WriteAllText("tests/combo-audit.log","PASS: "+tests+" controls: 7 selectors and 3 numeric fields, 35 mouse hover cycles, dark borders, popup/keyboard selection and numeric arrows.\n");Console.WriteLine(File.ReadAllText("tests/combo-audit.log"));return 0;
  }catch(Exception ex){File.WriteAllText("tests/combo-audit.log","FAIL "+ex);Console.WriteLine(ex);return 1;}
 }
}


