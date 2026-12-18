using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Aervue;
static class LayoutAudit {
 static readonly List<string> errors=new List<string>();
 static string log;
 static object Get(Launcher f,string name){return typeof(Launcher).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
 static void Call(Launcher f,string name,params object[] args){typeof(Launcher).GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,args);}
 static string Name(Control c){return c.GetType().Name+" '"+(c.Text??"")+"'";}
 static void Check(Control parent,string context){
  var visible=new List<Control>();
  foreach(Control child in parent.Controls)if(child.Visible)visible.Add(child);
  bool layoutContainer=parent is Section||parent is FlowLayoutPanel||parent is Form||parent is Panel;
  if(layoutContainer){
   foreach(Control child in visible){
    bool scrollContent=parent is ScrollableControl&&((ScrollableControl)parent).AutoScroll&&child is FlowLayoutPanel;
    if(!scrollContent&&!parent.ClientRectangle.Contains(child.Bounds)){
     errors.Add(context+" clipped: "+Name(child)+" "+child.Bounds+" outside "+Name(parent)+" "+parent.ClientRectangle);
    }
    if(child is Label && !child.AutoSize){
     var label=(Label)child;
     string text=label.Text;
     if(!String.IsNullOrEmpty(text)&&!text.Contains(Environment.NewLine)&&!(text.StartsWith("IP  ")||text.StartsWith("В сети:")||text.StartsWith("Ожидание")||text.StartsWith("Поиск")||text.StartsWith("Установка FFmpeg")||text.StartsWith("RAM ")||text.StartsWith("● "))){
      var measured=TextRenderer.MeasureText(text,label.Font,new Size(Int32.MaxValue,Int32.MaxValue),TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
      if(measured.Width>label.Width+2)errors.Add(context+" text clipped: "+Name(label)+" need "+measured.Width+"px, have "+label.Width+"px");
     }
    }
   }
   for(int i=0;i<visible.Count;i++)for(int j=i+1;j<visible.Count;j++){
    Rectangle intersection=Rectangle.Intersect(visible[i].Bounds,visible[j].Bounds);
    if(intersection.Width>0&&intersection.Height>0)errors.Add(context+" overlap: "+Name(visible[i])+" / "+Name(visible[j])+" "+intersection);
   }
  }
  foreach(var child in visible)if(child is Panel||child is Form)Check(child,context);
 }
 static void CollectFonts(Control c,Dictionary<Control,Font> fonts){
  fonts[c]=c.Font;foreach(Control child in c.Controls)CollectFonts(child,fonts);
 }
 static void SimulateDpi(Launcher f,float factor){
  var fonts=new Dictionary<Control,Font>();CollectFonts(f,fonts);
  f.AutoScaleMode=AutoScaleMode.None;f.Scale(new SizeF(factor,factor));
  foreach(var pair in fonts)pair.Key.Font=new Font(pair.Value.FontFamily,pair.Value.Size*factor,pair.Value.Style,pair.Value.Unit);
  Application.DoEvents();Call(f,"LayoutCards");
 }
 static void Snapshot(Launcher f,string label){
  if(f.Width<2200&&f.Height<1600)using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,f.ClientRectangle);b.Save("tests/layout-"+label+".png");}
 }
 [STAThread] static int Main(){
  Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);Application.EnableVisualStyles();log=Path.GetFullPath("tests/layout-audit.log");File.WriteAllText(log,"");
  try{foreach(bool host in new[]{true,false}){
   foreach(float factor in new[]{1f,1.25f,1.5f,2f}){
    var f=new Launcher(host);f.Show();Application.DoEvents();
    if(factor!=1f)SimulateDpi(f,factor);
    string prefix=(host?"host":"client")+"-"+Math.Round(factor*100);
    Call(f,"Navigate",false);Application.DoEvents();Check(f,prefix+" home");Snapshot(f,prefix+"-home");
    Call(f,"Navigate",true);Application.DoEvents();Check(f,prefix+" components");Snapshot(f,prefix+"-components");
    Call(f,"ToggleSidebar");Application.DoEvents();Check(f,prefix+" collapsed components");Snapshot(f,prefix+"-collapsed");
    Call(f,"Navigate",false);Application.DoEvents();Check(f,prefix+" collapsed home");
    Call(f,"ToggleSidebar");Application.DoEvents();
    if(factor==1f){
     f.ClientSize=new Size(780,500);Application.DoEvents();Call(f,"LayoutCards");Application.DoEvents();
     var scroll=(Panel)Get(f,"scroll");if(!scroll.HorizontalScroll.Visible||!scroll.VerticalScroll.Visible)errors.Add(prefix+" compact window did not expose both scrollbars.");
     Check(f,prefix+" compact");
     scroll.AutoScrollPosition=new Point(10000,10000);Application.DoEvents();
     if(scroll.HorizontalScroll.Value<=0||scroll.VerticalScroll.Value<=0)errors.Add(prefix+" compact window could not scroll to lower/right controls.");
     Snapshot(f,prefix+"-compact-scroll");
    }
    f.Close();f.Dispose();Application.DoEvents();
   }
  }
  }catch(Exception ex){errors.Add(ex.ToString());}foreach(var error in errors)File.AppendAllText(log,error+Environment.NewLine);
  File.AppendAllText(log,errors.Count==0?"PASS: 32 page/sidebar combinations and 2 compact-window scroll checks; 100%, 125%, 150%, 200% simulated DPI (bounds and fonts).\n":"FAIL: "+errors.Count+" issues.\n");
  Console.WriteLine(File.ReadAllText(log));return errors.Count==0?0:1;
 }
}



