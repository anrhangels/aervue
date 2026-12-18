using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.VisualBasic.Devices;
using System.Reflection;
[assembly: AssemblyCompany("Aervue")]
[assembly: AssemblyProduct("Aervue")]
[assembly: AssemblyVersion("1.1.2.0")]
#if SETUP
[assembly: AssemblyTitle("Aervue Setup")]
#elif UNINSTALL
[assembly: AssemblyTitle("Aervue Uninstaller")]
#elif HOST
[assembly: AssemblyTitle("Aervue Host")]
#else
[assembly: AssemblyTitle("Aervue Client")]
#endif

namespace Aervue {
static class Program {
 [STAThread] static void Main(string[] args) {
  Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
#if HOST
  Application.Run(new Launcher(true));
#else
  Application.Run(new Launcher(false));
#endif
 }
}
sealed class Target {
 public IntPtr Handle; public int ProcessId; public string Title;
 public override string ToString(){return Title;}
}
static class Native {
 public delegate bool EnumCallback(IntPtr hwnd,IntPtr data);
 [DllImport("user32.dll")] public static extern bool EnumWindows(EnumCallback callback,IntPtr data);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int count);
 [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hwnd,out int pid);
 [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);
 [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr thumbnail);
 [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
 [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail,out Size size);
 [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Thumbnail props);
 [StructLayout(LayoutKind.Sequential)] public struct Rect {public int L,T,R,B;}
 [StructLayout(LayoutKind.Sequential)] public struct Thumbnail {public int Flags; public Rect Destination,Source; public byte Opacity; [MarshalAs(UnmanagedType.Bool)] public bool Visible; [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;}
 public static List<Target> Windows(){
  var list=new List<Target>(); int own=Process.GetCurrentProcess().Id;
  EnumWindows(delegate(IntPtr h,IntPtr d){
   int pid,cloaked; GetWindowThreadProcessId(h,out pid);
   if(pid==own||!IsWindowVisible(h)||IsIconic(h))return true;
   DwmGetWindowAttribute(h,14,out cloaked,4); if(cloaked!=0)return true;
   var title=new StringBuilder(512); GetWindowText(h,title,title.Capacity);
   if(title.Length>0)list.Add(new Target{Handle=h,ProcessId=pid,Title=title.ToString()});return true;
  },IntPtr.Zero); list.Sort((a,b)=>String.Compare(a.Title,b.Title,StringComparison.CurrentCultureIgnoreCase));return list;
 }
 public static bool Valid(Target t){int pid;if(t==null||!IsWindow(t.Handle))return false; GetWindowThreadProcessId(t.Handle,out pid);return pid==t.ProcessId;}
}
static class Network {
 public const int ControlPort=47920,VideoPort=47921;
 public static bool Local(IPAddress address){
  if(address.AddressFamily!=AddressFamily.InterNetwork)return false;
  byte[] b=address.GetAddressBytes();
  return b[0]==127||b[0]==10||(b[0]==192&&b[1]==168)||(b[0]==172&&b[1]>=16&&b[1]<=31)||(b[0]==169&&b[1]==254);
 }
 public static string Addresses(){
  var found=new List<string>();
  foreach(var n in NetworkInterface.GetAllNetworkInterfaces())if(n.OperationalStatus==OperationalStatus.Up)
   foreach(var a in n.GetIPProperties().UnicastAddresses)if(Local(a.Address)&&!IPAddress.IsLoopback(a.Address)) found.Add(a.Address.ToString());
  return found.Count==0?"127.0.0.1":String.Join("  /  ",found.ToArray());
 }
 public static void Write(NetworkStream s,string line){byte[] b=Encoding.UTF8.GetBytes(line+"\n");s.Write(b,0,b.Length);}
 public static string Read(NetworkStream s){
  var b=new List<byte>(); while(b.Count<256){int v=s.ReadByte();if(v<0)throw new IOException("Соединение закрыто");if(v==10)return Encoding.UTF8.GetString(b.ToArray()); if(v!=13)b.Add((byte)v);}
  throw new IOException("Слишком длинное сообщение");
 }
}
sealed class DiscoveredPeer {
 public IPAddress Address;public string Name,InstanceId; public bool Ready;public DateTime Seen;
 public override string ToString(){return Name+"   /   "+Address+(Ready?"   ·   готов":"   ·   ожидание");}
}
sealed class Discovery:IDisposable {
 public const int HostPort=47922,ClientPort=47923;
 readonly bool host; readonly UdpClient socket;readonly Func<string> announcement;readonly Action<DiscoveredPeer> onPeer;readonly string instanceId=Guid.NewGuid().ToString("N");
 volatile bool disposed;
 public Discovery(bool isHost,Func<string> status,Action<DiscoveredPeer> callback){
  host=isHost;announcement=status;onPeer=callback;
  socket=new UdpClient(AddressFamily.InterNetwork);socket.EnableBroadcast=true;
  socket.Client.Bind(new IPEndPoint(IPAddress.Any,host?HostPort:ClientPort));socket.Client.ReceiveTimeout=400;
  Task.Run(()=>Loop());
 }
 static IEnumerable<IPAddress> Destinations(){
  var addresses=new HashSet<IPAddress>{IPAddress.Loopback,IPAddress.Broadcast};
  foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())if(adapter.OperationalStatus==OperationalStatus.Up)
   foreach(var uni in adapter.GetIPProperties().UnicastAddresses){
    IPAddress ip=uni.Address;if(!Network.Local(ip)||IPAddress.IsLoopback(ip)||uni.IPv4Mask==null)continue;
    byte[] b=ip.GetAddressBytes(),mask=uni.IPv4Mask.GetAddressBytes();for(int i=0;i<4;i++)b[i]=(byte)(b[i]|~mask[i]);addresses.Add(new IPAddress(b));
   }
  return addresses;
 }
 void Loop(){
  DateTime next=DateTime.MinValue;
  while(!disposed){
   if(DateTime.UtcNow>=next){
    next=DateTime.UtcNow.AddSeconds(2);
    try{
     string[] status=announcement().Split(new[]{'|'},2);byte[] packet=Encoding.UTF8.GetBytes("CS2DISC/2|"+(host?"HOST":"CLIENT")+"|"+status[0]+"|"+instanceId+"|"+status[1]);
     foreach(IPAddress ip in Destinations())try{socket.Send(packet,packet.Length,new IPEndPoint(ip,host?ClientPort:HostPort));}catch(SocketException){}
    }catch(ObjectDisposedException){return;}catch{}
   }
   try{
    IPEndPoint remote=new IPEndPoint(IPAddress.Any,0);byte[] bytes=socket.Receive(ref remote);
    if(bytes.Length>256||!Network.Local(remote.Address)||remote.Port!=(host?ClientPort:HostPort))continue;
    string[] message=Encoding.UTF8.GetString(bytes).Split(new[]{'|'},5);
    Guid peerId;if(message.Length!=5||message[0]!="CS2DISC/2"||message[1]!=(host?"CLIENT":"HOST")||!Guid.TryParseExact(message[3],"N",out peerId))continue;
    string name=message[4].Replace("\r","").Replace("\n","");if(name.Length>50)name=name.Substring(0,50);
    onPeer(new DiscoveredPeer{Address=remote.Address,Name=name,InstanceId=peerId.ToString("N"),Ready=message[2]=="1",Seen=DateTime.UtcNow});
   }catch(SocketException){}catch(ObjectDisposedException){return;}catch{}
  }
 }
 public void Dispose(){disposed=true;socket.Close();}
}
static class BrandMark {
 public const string ResourceName="Aervue.Brand.png";
 public static Bitmap Load(){
  using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)){
   if(stream==null)throw new InvalidOperationException("Aervue brand resource is missing.");
   using(var original=new Bitmap(stream))return new Bitmap(original);
  }
 }
}
sealed class Settings {
 readonly string file;
 readonly Dictionary<string,string> data=new Dictionary<string,string>();
 public Settings(bool host){
  string dir=Environment.GetEnvironmentVariable("AERVUE_SETTINGS_DIR");if(String.IsNullOrEmpty(dir))dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Aervue");Directory.CreateDirectory(dir);
  file=Path.Combine(dir,host?"host.conf":"client.conf");
  if(!File.Exists(file)&&String.IsNullOrEmpty(Environment.GetEnvironmentVariable("AERVUE_SETTINGS_DIR"))){
   string legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CheaterStrike2",host?"host.conf":"client.conf");
   try{if(File.Exists(legacy))File.Copy(legacy,file);}catch(IOException){}
  }
  if(File.Exists(file))foreach(string line in File.ReadAllLines(file)){int p=line.IndexOf('=');if(p>0)data[line.Substring(0,p)]=line.Substring(p+1);}
 }
 public string Get(string k,string fallback){string v;return data.TryGetValue(k,out v)?v:fallback;}
 public void Set(string k,string v){data[k]=v.Replace("\r","").Replace("\n","");}
 public void Save(){var lines=new List<string>();foreach(var pair in data)lines.Add(pair.Key+"="+pair.Value);File.WriteAllLines(file,lines.ToArray());}
}
sealed class DarkCheckBox:CheckBox {
 public Color Accent=Color.FromArgb(210,201,187); public DarkCheckBox(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);}
 protected override void OnPaint(PaintEventArgs e){
  Color tone=Accent;
  e.Graphics.Clear(Parent==null?Color.FromArgb(18,18,18):Parent.BackColor);
  float scale=e.Graphics.DpiX/96f;int check=(int)Math.Round(14*scale);int y=(Height-check)/2;
  using(var brush=new SolidBrush(Checked?tone:Color.FromArgb(28,27,26)))e.Graphics.FillRectangle(brush,0,y,check,check);
  using(var pen=new Pen(Color.FromArgb(90,85,78)))e.Graphics.DrawRectangle(pen,0,y,check-1,check-1);
  if(Checked)using(var pen=new Pen(Color.FromArgb(18,18,18),1.6f)){
   e.Graphics.DrawLine(pen,3*scale,y+7*scale,6*scale,y+10*scale);e.Graphics.DrawLine(pen,6*scale,y+10*scale,11*scale,y+4*scale);
  }
  TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle((int)(20*scale),0,Math.Max(0,Width-(int)(20*scale)),Height),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
 }
}
sealed class DarkButton:Button {
 readonly System.Windows.Forms.Timer animation=new System.Windows.Forms.Timer{Interval=16};
 float hover=0,target=0;
 public DarkButton(){
  SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
  animation.Tick+=(s,e)=>{hover+=(target-hover)*.28f;if(Math.Abs(hover-target)<.015f){hover=target;animation.Stop();}Invalidate();};
  MouseEnter+=(s,e)=>{target=1;animation.Start();};MouseLeave+=(s,e)=>{target=0;animation.Start();};EnabledChanged+=(s,e)=>Invalidate();
 }
 protected override void Dispose(bool disposing){if(disposing)animation.Dispose();base.Dispose(disposing);}
 protected override void OnPaint(PaintEventArgs e){
  Color baseColor=Enabled?BackColor:Color.FromArgb(24,24,24);
  Color lit=BackColor.GetBrightness()>.5f?Color.FromArgb(247,242,234):Color.FromArgb(57,54,49);
  Color fill=Color.FromArgb((int)(baseColor.R+(lit.R-baseColor.R)*hover),(int)(baseColor.G+(lit.G-baseColor.G)*hover),(int)(baseColor.B+(lit.B-baseColor.B)*hover));
  if(!Enabled)fill=baseColor;
  using(var brush=new SolidBrush(fill))e.Graphics.FillRectangle(brush,ClientRectangle);
  using(var pen=new Pen(Focused&&Enabled?Color.FromArgb(194,187,174):Color.FromArgb(65,62,58)))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
  TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Enabled?ForeColor:Color.FromArgb(112,108,102),TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.EndEllipsis);
 }
}
sealed class DarkCombo:Control {
 static readonly Color Fill=Color.FromArgb(29,28,27), Fore=Color.FromArgb(224,215,203), Edge=Color.FromArgb(80,73,68);
 readonly List<object> items=new List<object>();
 int selected=-1;
 bool hovered;
 Form popup;
 public event EventHandler SelectionChangeCommitted;
 public DarkCombo(){
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
  BackColor=Fill;ForeColor=Fore;TabStop=true;Cursor=Cursors.Hand;AccessibleRole=AccessibleRole.ComboBox;
 }
 public List<object> Items {get{return items;}}
 public int SelectedIndex {
  get{return selected>=0&&selected<items.Count?selected:-1;}
  set{selected=value>=0&&value<items.Count?value:-1;Invalidate();OnTextChanged(EventArgs.Empty);}
 }
 public object SelectedItem {get{return SelectedIndex<0?null:items[SelectedIndex];}set{SelectedIndex=items.IndexOf(value);}}
 public override string Text {get{return Convert.ToString(SelectedItem)??"";}set{SelectedIndex=items.IndexOf(value);}}
 public bool DroppedDown {get{return popup!=null&&popup.Visible;}}
 public void BeginUpdate(){SuspendLayout();}
 public void EndUpdate(){ResumeLayout();Invalidate();}
 protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(Fill);}
 protected override void OnPaint(PaintEventArgs e){
  Rectangle b=ClientRectangle;if(b.Width<2||b.Height<2)return;float scale=e.Graphics.DpiX/96f;
  Color stroke=Enabled&&(hovered||Focused||DroppedDown)?Color.FromArgb(133,124,111):Edge;
  using(var brush=new SolidBrush(Enabled?Fill:Color.FromArgb(23,23,23)))e.Graphics.FillRectangle(brush,b);
  using(var pen=new Pen(stroke))e.Graphics.DrawRectangle(pen,0,0,b.Width-1,b.Height-1);
  TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle((int)(7*scale),0,Math.Max(1,b.Width-(int)(29*scale)),b.Height),Enabled?Fore:Color.FromArgb(125,120,112),TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
  float x=b.Width-15*scale,y=b.Height/2f;
  using(var pen=new Pen(Enabled?Fore:Color.FromArgb(125,120,112),1.25f*scale)){
   e.Graphics.DrawLine(pen,x-4*scale,y-2*scale,x,y+2*scale);e.Graphics.DrawLine(pen,x,y+2*scale,x+4*scale,y-2*scale);
  }
 }
 protected override void OnMouseEnter(EventArgs e){hovered=true;Invalidate();base.OnMouseEnter(e);}
 protected override void OnMouseLeave(EventArgs e){hovered=false;Invalidate();base.OnMouseLeave(e);}
 protected override void OnGotFocus(EventArgs e){Invalidate();base.OnGotFocus(e);}
 protected override void OnLostFocus(EventArgs e){Invalidate();base.OnLostFocus(e);}
 protected override void OnEnabledChanged(EventArgs e){if(!Enabled)ClosePopup();Invalidate();base.OnEnabledChanged(e);}
 protected override void OnMouseDown(MouseEventArgs e){
  base.OnMouseDown(e);if(e.Button!=MouseButtons.Left||!Enabled)return;
  Focus();if(DroppedDown)ClosePopup();else OpenPopup();
 }
 protected override bool IsInputKey(Keys keyData){
  Keys k=keyData&Keys.KeyCode;
  return k==Keys.Up||k==Keys.Down||k==Keys.Home||k==Keys.End||k==Keys.Enter||k==Keys.Escape||base.IsInputKey(keyData);
 }
 protected override void OnKeyDown(KeyEventArgs e){
  if(e.KeyCode==Keys.F4||e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter||(e.Alt&&e.KeyCode==Keys.Down)){
   if(DroppedDown)ClosePopup();else OpenPopup();e.Handled=true;e.SuppressKeyPress=true;return;
  }
  if(e.KeyCode==Keys.Escape&&DroppedDown){ClosePopup();e.Handled=true;return;}
  if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down||e.KeyCode==Keys.Home||e.KeyCode==Keys.End){
   int next=e.KeyCode==Keys.Home?0:e.KeyCode==Keys.End?items.Count-1:SelectedIndex+(e.KeyCode==Keys.Up?-1:1);
   if(items.Count>0)Commit(Math.Max(0,Math.Min(items.Count-1,next)));e.Handled=true;e.SuppressKeyPress=true;return;
  }
  base.OnKeyDown(e);
 }
 void Commit(int index){
  if(index<0||index>=items.Count)return;
  SelectedIndex=index;ClosePopup();Focus();var handler=SelectionChangeCommitted;if(handler!=null)handler(this,EventArgs.Empty);
 }
 void ClosePopup(){var current=popup;if(current!=null&&!current.IsDisposed)current.Close();}
 void OpenPopup(){
  if(!Enabled||items.Count==0||DroppedDown)return;
  int rowHeight=Math.Max(Font.Height+9,Height-4);
  Rectangle working=Screen.FromControl(this).WorkingArea;Point top=PointToScreen(Point.Empty);
  int below=working.Bottom-(top.Y+Height),above=top.Y-working.Top;
  int rows=Math.Min(items.Count,Math.Max(1,Math.Min(9,Math.Max(below,above)/Math.Max(1,rowHeight))));
  int h=rows*rowHeight+2;
  var list=new PopupList(items,SelectedIndex,Font,rowHeight,rows,Commit,ClosePopup);
  list.Size=new Size(Math.Max(80,Width-2),h-2);
  var menu=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,BackColor=Edge,Padding=new Padding(1),ShowInTaskbar=false,ClientSize=new Size(list.Width+2,h),Text="Aervue selection",AutoScaleMode=AutoScaleMode.None};
  list.Dock=DockStyle.Fill;menu.Controls.Add(list);popup=menu;
  menu.FormClosed+=(sender,args)=>{if(popup==menu)popup=null;if(!IsDisposed)Invalidate();};
  menu.Deactivate+=(sender,args)=>{if(!menu.IsDisposed&&menu.Visible)menu.Close();};
  int x=Math.Max(working.Left,Math.Min(top.X,working.Right-menu.Width));
  int y=below>=h||below>=above?top.Y+Height:top.Y-h;
  menu.Location=new Point(x,Math.Max(working.Top,Math.Min(y,working.Bottom-h)));
  Form owner=FindForm();if(owner!=null)menu.Show(owner);else menu.Show();list.Focus();Invalidate();
 }
 protected override void Dispose(bool disposing){if(disposing)ClosePopup();base.Dispose(disposing);}
 sealed class PopupList:Control {
  readonly List<object> rows;readonly int rowHeight,visibleRows;readonly Action<int> commit;readonly Action dismiss;
  int first,active;
  public PopupList(List<object> items,int current,Font font,int rowHeight,int visibleRows,Action<int> commit,Action dismiss){
   rows=new List<object>(items);this.rowHeight=rowHeight;this.visibleRows=visibleRows;this.commit=commit;this.dismiss=dismiss;
   Font=font;BackColor=Fill;ForeColor=Fore;TabStop=true;active=Math.Max(0,current);first=Math.Max(0,Math.Min(active,rows.Count-visibleRows));
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable|ControlStyles.ResizeRedraw,true);
  }
  protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(Fill);}
  protected override void OnPaint(PaintEventArgs e){
   for(int i=0;i<visibleRows&&first+i<rows.Count;i++){
    int index=first+i;var bounds=new Rectangle(0,i*rowHeight,Width,rowHeight);
    using(var brush=new SolidBrush(index==active?Color.FromArgb(66,62,55):Fill))e.Graphics.FillRectangle(brush,bounds);
    TextRenderer.DrawText(e.Graphics,Convert.ToString(rows[index]),Font,new Rectangle(7,bounds.Y,Math.Max(1,Width-17),rowHeight),Fore,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
   }
   if(rows.Count>visibleRows){int thumb=Math.Max(10,Height*visibleRows/rows.Count);int y=(Height-thumb)*first/Math.Max(1,rows.Count-visibleRows);
    using(var brush=new SolidBrush(Color.FromArgb(90,83,74)))e.Graphics.FillRectangle(brush,Width-4,y,3,thumb);}
  }
  protected override void OnMouseMove(MouseEventArgs e){int i=first+e.Y/rowHeight;if(i>=0&&i<rows.Count&&active!=i){active=i;Invalidate();}base.OnMouseMove(e);}
  protected override void OnMouseDown(MouseEventArgs e){int i=first+e.Y/rowHeight;if(e.Button==MouseButtons.Left&&i>=0&&i<rows.Count)commit(i);else base.OnMouseDown(e);}
  protected override void OnMouseWheel(MouseEventArgs e){first=Math.Max(0,Math.Min(rows.Count-visibleRows,first-(e.Delta/120)*3));Invalidate();}
  protected override bool IsInputKey(Keys keyData){return true;}
  protected override void OnKeyDown(KeyEventArgs e){
   if(e.KeyCode==Keys.Escape){dismiss();return;}if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Space){commit(active);return;}
   int next=active;
   if(e.KeyCode==Keys.Up)next--;else if(e.KeyCode==Keys.Down)next++;else if(e.KeyCode==Keys.PageUp)next-=visibleRows;else if(e.KeyCode==Keys.PageDown)next+=visibleRows;else if(e.KeyCode==Keys.Home)next=0;else if(e.KeyCode==Keys.End)next=rows.Count-1;else{base.OnKeyDown(e);return;}
   active=Math.Max(0,Math.Min(rows.Count-1,next));if(active<first)first=active;if(active>=first+visibleRows)first=active-visibleRows+1;Invalidate();e.Handled=true;
  }
 }
}
sealed class DarkNumber:Control {
 static readonly Color Fill=Color.FromArgb(29,28,27), Fore=Color.FromArgb(224,215,203), Edge=Color.FromArgb(80,73,68);
 readonly TextBox editor=new TextBox();
 decimal minimum=0,maximum=100,increment=1,value;
 int hoverPart;
 int ArrowWidth {get{return Math.Max(20,(int)Math.Round(22*DeviceDpi/96.0));}}
 public DarkNumber(){
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
  BackColor=Fill;ForeColor=Fore;AccessibleRole=AccessibleRole.SpinButton;
  editor.BorderStyle=BorderStyle.None;editor.BackColor=Fill;editor.ForeColor=Fore;editor.Text="0";editor.Font=Font;
  editor.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down){Value=Value+(e.KeyCode==Keys.Up?increment:-increment);e.SuppressKeyPress=true;}else if(e.KeyCode==Keys.Enter){CommitText();e.SuppressKeyPress=true;}};
  editor.LostFocus+=(s,e)=>{CommitText();Invalidate();};editor.GotFocus+=(s,e)=>Invalidate();
  Controls.Add(editor);TabStop=false;
 }
 public decimal Minimum{get{return minimum;}set{minimum=value;if(maximum<minimum)maximum=minimum;Value=this.value;}}
 public decimal Maximum{get{return maximum;}set{maximum=Math.Max(minimum,value);Value=this.value;}}
 public decimal Increment{get{return increment;}set{increment=Math.Max(1,value);}}
 public decimal Value{get{CommitText();return value;}set{this.value=Math.Max(minimum,Math.Min(maximum,value));editor.Text=this.value.ToString(System.Globalization.CultureInfo.InvariantCulture);Invalidate();}}
 void CommitText(){
  decimal parsed;
  if(decimal.TryParse(editor.Text,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out parsed))value=Math.Max(minimum,Math.Min(maximum,parsed));
  string display=value.ToString(System.Globalization.CultureInfo.InvariantCulture);
  if(editor.Text!=display)editor.Text=display;
 }
 protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);if(editor!=null){editor.Font=Font;LayoutEditor();}}
 protected override void OnResize(EventArgs e){base.OnResize(e);LayoutEditor();}
 void LayoutEditor(){if(editor==null)return;editor.SetBounds(6,Math.Max(2,(Height-editor.PreferredHeight)/2),Math.Max(1,Width-ArrowWidth-10),editor.PreferredHeight);}
 protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(Fill);}
 protected override void OnPaint(PaintEventArgs e){
  int w=Width,h=Height;if(w<3||h<3)return;int arrow=ArrowWidth,x=w-arrow,y=h/2;
  Color stroke=ContainsFocus?Color.FromArgb(133,124,111):Edge;
  using(var brush=new SolidBrush(Enabled?Fill:Color.FromArgb(23,23,23)))e.Graphics.FillRectangle(brush,ClientRectangle);
  using(var brush=new SolidBrush(hoverPart==1&&Enabled?Color.FromArgb(58,54,49):Color.FromArgb(34,32,30)))e.Graphics.FillRectangle(brush,x,1,arrow-1,y-1);
  using(var brush=new SolidBrush(hoverPart==2&&Enabled?Color.FromArgb(58,54,49):Color.FromArgb(34,32,30)))e.Graphics.FillRectangle(brush,x,y,arrow-1,h-y-1);
  using(var pen=new Pen(stroke)){e.Graphics.DrawRectangle(pen,0,0,w-1,h-1);e.Graphics.DrawLine(pen,x,0,x,h-1);e.Graphics.DrawLine(pen,x,y,w-1,y);}
  Color arrowColor=Enabled?Fore:Color.FromArgb(112,108,102);int cx=x+arrow/2;
  using(var pen=new Pen(arrowColor,1.2f)){
   int upper=y/2,lower=y+(h-y)/2;
   e.Graphics.DrawLine(pen,cx-3,upper+2,cx,upper-1);e.Graphics.DrawLine(pen,cx,upper-1,cx+3,upper+2);
   e.Graphics.DrawLine(pen,cx-3,lower-2,cx,lower+1);e.Graphics.DrawLine(pen,cx,lower+1,cx+3,lower-2);
  }
 }
 protected override void OnMouseMove(MouseEventArgs e){int part=e.X>=Width-ArrowWidth?(e.Y<Height/2?1:2):0;if(hoverPart!=part){hoverPart=part;Invalidate();}base.OnMouseMove(e);}
 protected override void OnMouseLeave(EventArgs e){hoverPart=0;Invalidate();base.OnMouseLeave(e);}
 protected override void OnMouseDown(MouseEventArgs e){if(Enabled&&e.Button==MouseButtons.Left){if(e.X>=Width-ArrowWidth)Value=Value+(e.Y<Height/2?increment:-increment);editor.Focus();}base.OnMouseDown(e);}
}
sealed class Section:Panel {
 public string Caption; public Section(string caption){Caption=caption;BackColor=Color.FromArgb(18,18,18);Padding=new Padding(14,25,14,12);Margin=new Padding(0,0,0,8);DoubleBuffered=true;}
 protected override void OnPaint(PaintEventArgs e){
  base.OnPaint(e); using(var pen=new Pen(Color.FromArgb(62,59,55)))e.Graphics.DrawRectangle(pen,0,7,Width-1,Height-8);
  using(var font=new Font("Consolas",9))using(var bg=new SolidBrush(BackColor))using(var fg=new SolidBrush(Color.FromArgb(181,170,155))){
   string title=" // "+Caption+" _ ";SizeF size=e.Graphics.MeasureString(title,font);
   e.Graphics.FillRectangle(bg,12,0,size.Width+4,17);e.Graphics.DrawString(title,font,fg,12,0);
  }
 }
}
sealed class Launcher:Form {
 readonly bool host; readonly Settings settings;
 static readonly Color Bg=Color.FromArgb(13,13,13), Field=Color.FromArgb(28,27,26), TextColor=Color.FromArgb(232,225,215), Dim=Color.FromArgb(163,157,148);
 Color accent=Color.FromArgb(210,201,187);
 readonly Label state=new Label(), detail=new Label(), metrics=new Label(), runtime=new Label();
 FlowLayoutPanel content; Panel preview,header,scroll; PictureBox avatar,brandLogo; Label previewHint; Section components;
 Panel sidebar; Button navHome,navComponents,navToggle; Label navCaption,navFoot,ffmpegStatus,ffplayStatus; readonly ToolTip navTips=new ToolTip(); bool sidebarOpen=true,componentsPage=false;
 DarkCombo windows,res,fps,codec,decoder,appearance;DarkNumber bitrate,ram,cpu;TextBox address,profile;CheckBox reconnect;
 Button start,stop,accept,reject,repair,stressStart,stressStop;
 Target selected;IntPtr thumbnail;
 Discovery discovery; readonly Dictionary<string,DiscoveredPeer> peers=new Dictionary<string,DiscoveredPeer>(); DarkCombo discoveredHosts;Label discoveryLabel;volatile string discoveryName="Observer";
 TcpListener listener; TcpClient connection; volatile bool running; int generation;
 readonly object netLock=new object();
 ManualResetEventSlim decision; volatile bool approved;
 Process media; string lastMedia="", mediaStats=""; volatile bool mediaFailed; bool closing;
 CancellationTokenSource stressCancel; Task stressTask;
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();System.Windows.Forms.Timer transition;
 TimeSpan lastCpu; int lastMediaPid; TimeSpan lastMediaCpu; DateTime lastMeasure=DateTime.UtcNow;
 string EngineDir {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime");}}
 string Engine(string name){return Path.Combine(EngineDir,name+".exe");}
 bool Ready { get {return File.Exists(Engine("ffmpeg"))&&File.Exists(Engine("ffplay"));} }
 public Launcher(bool isHost){
  host=isHost;settings=new Settings(host);SuspendLayout();
  AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  try{accent=ColorTranslator.FromHtml(settings.Get("accent","#D2C9BB"));if(accent.ToArgb()==Color.FromArgb(195,83,67).ToArgb())accent=Color.FromArgb(210,201,187);}catch{}
  Text="Aervue "+(host?"Host":"Client"); Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); BackColor=Bg;ForeColor=TextColor;Font=new Font("Segoe UI",10);
  FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.CenterScreen;
  sidebarOpen=settings.Get("sidebar","1")=="1";ClientSize=new Size(sidebarOpen?1026:906,host?718:690);MinimumSize=new Size(650,480);
  var root=new Panel{Dock=DockStyle.Fill,Padding=new Padding(10),BackColor=Bg};Controls.Add(root);
  header=new Panel{Dock=DockStyle.Top,Height=66,BackColor=Bg};root.Controls.Add(header);
  brandLogo=new PictureBox{Location=new Point(9,8),Size=new Size(48,48),SizeMode=PictureBoxSizeMode.Zoom,Image=BrandMark.Load()};header.Controls.Add(brandLogo);
  var brand=new Label{Text="AERVUE",Font=new Font("Segoe UI Semibold",18.5f,FontStyle.Bold),AutoSize=true,Location=new Point(68,4)};header.Controls.Add(brand);
  var sub=new Label{Text="// "+(host?"HOST / TRANSMIT":"CLIENT / OBSERVE")+"  ·  LAN  ·  v1.1.2",Font=new Font("Consolas",9),ForeColor=Dim,AutoSize=true,Location=new Point(71,47)};header.Controls.Add(sub);
  var close=MakeButton("×",false);close.Size=new Size(30,26);close.Anchor=AnchorStyles.Top|AnchorStyles.Right;close.Location=new Point(header.Width-30,10);header.Controls.Add(close);close.Click+=(s,e)=>Close();
  var min=MakeButton("—",false);min.Size=new Size(30,26);min.Anchor=AnchorStyles.Top|AnchorStyles.Right;min.Location=new Point(header.Width-66,10);header.Controls.Add(min);min.Click+=(s,e)=>WindowState=FormWindowState.Minimized;
  header.MouseDown+=(s,e)=>Drag(e);brand.MouseDown+=(s,e)=>Drag(e);brandLogo.MouseDown+=(s,e)=>Drag(e);sub.MouseDown+=(s,e)=>Drag(e);
  var footer=new Panel{Dock=DockStyle.Bottom,Height=66,Padding=new Padding(10),BackColor=Field};root.Controls.Add(footer);
  var statusLine=new Panel{Dock=DockStyle.Top,Height=22};footer.Controls.Add(statusLine);
  state.Dock=DockStyle.Left;state.Width=365;state.Font=new Font("Consolas",10,FontStyle.Bold);state.ForeColor=accent;state.Text="● ГОТОВ";statusLine.Controls.Add(state);
  metrics.Dock=DockStyle.Fill;metrics.TextAlign=ContentAlignment.MiddleRight;metrics.ForeColor=Dim;metrics.AutoEllipsis=true;statusLine.Controls.Add(metrics);metrics.BringToFront();state.TextAlign=ContentAlignment.MiddleLeft;state.AutoEllipsis=true;statusLine.Resize+=(s,e)=>state.Width=Math.Min(Px(365),statusLine.ClientSize.Width/2);
  detail.Dock=DockStyle.Bottom;detail.Height=22;detail.ForeColor=Dim;detail.AutoEllipsis=true;footer.Controls.Add(detail);
  BuildSidebar(root);
  scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(8,0,5,0)};root.Controls.Add(scroll);scroll.BringToFront();
  content=new FlowLayoutPanel{Location=new Point(8,0),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(0),BackColor=Bg};scroll.Controls.Add(content);
  scroll.Resize+=(s,e)=>LayoutCards();scroll.Scroll+=(s,e)=>UpdateThumbnail();
  if(host)BuildHost();else BuildClient();
  BuildComponents();
  Navigate(false);
  UpdateRuntime();ResumeLayout(true);LayoutCards();
  timer.Interval=700;timer.Tick+=(s,e)=>Tick();timer.Start();
  Shown+=(s,e)=>{
   FitWindow();LayoutCards();if(host)RefreshWindows();StartDiscovery();
   transition=new System.Windows.Forms.Timer{Interval=16};Opacity=.65;
   transition.Tick+=(sender,args)=>{if(closing||IsDisposed){transition.Stop();return;}Opacity=Math.Min(1,Opacity+.055);if(Opacity>=1)transition.Stop();};
   transition.Start();
  };
  FormClosing+=(s,e)=>{closing=true;timer.Stop();timer.Dispose();if(transition!=null){transition.Stop();transition.Dispose();}navTips.Dispose();if(discovery!=null)discovery.Dispose();StopSession();StopStress();SaveSettings();if(thumbnail!=IntPtr.Zero)Native.DwmUnregisterThumbnail(thumbnail);};
 }
 [DllImport("user32.dll")] static extern bool ReleaseCapture();
 [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
 void Drag(MouseEventArgs e){if(e.Button==MouseButtons.Left){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}}
 void Ui(Action a){if(closing||IsDisposed)return;try{if(InvokeRequired)BeginInvoke(a);else a();}catch(InvalidOperationException){}}
 void Status(string text){Ui(()=>state.Text="● "+text);}
 void Info(string text){Ui(()=>detail.Text=text);}
 Button MakeButton(string text,bool primary){
  var b=new DarkButton{Text=text,FlatStyle=FlatStyle.Flat,BackColor=primary?accent:Field,ForeColor=primary?Bg:TextColor,Font=new Font("Segoe UI",10,primary?FontStyle.Bold:FontStyle.Regular),Cursor=Cursors.Hand};
  b.FlatAppearance.BorderColor=Color.FromArgb(80,73,68);b.FlatAppearance.MouseOverBackColor=primary?ControlPaint.Light(accent,.15f):Color.FromArgb(55,50,45);return b;
 }
 Button PlaceButton(Control p,string text,int x,int y,int w,bool primary){var b=MakeButton(text,primary);b.SetBounds(x,y,w,34);p.Controls.Add(b);return b;}
 Label LabelAt(Control p,string text,int x,int y,int width){var l=new Label{Text=text,ForeColor=Dim,AutoEllipsis=true,UseMnemonic=false};l.SetBounds(x,y,width,23);p.Controls.Add(l);return l;}
 DarkCombo Combo(Control p,int x,int y,int w,string[] options,string value){
  var b=new DarkCombo();b.SetBounds(x,y,w,30);b.Items.AddRange(options);if(b.Items.Count>0)b.SelectedIndex=Math.Max(0,b.Items.IndexOf(value));p.Controls.Add(b);return b;
 }
 TextBox TextAt(Control p,int x,int y,int w,string value){var t=new TextBox{Text=value,BackColor=Field,ForeColor=TextColor,BorderStyle=BorderStyle.FixedSingle};t.SetBounds(x,y,w,30);p.Controls.Add(t);return t;}
 DarkNumber Number(Control p,int x,int y,int w,int min,int max,int value,int increment=1){var n=new DarkNumber{Minimum=min,Maximum=max,Value=Math.Max(min,Math.Min(max,value)),Increment=increment};n.SetBounds(x,y,w,30);p.Controls.Add(n);return n;}
 Section AddSection(string title,int height){var p=new Section(title){Width=795,Height=height};content.Controls.Add(p);return p;}
 int IntSetting(string k,int fallback){int v;return int.TryParse(settings.Get(k,""),out v)?v:fallback;}
 int Px(int units){return header==null?units:(int)Math.Round(units*header.Height/66.0);}
 void LayoutCards(){
  if(scroll==null||content==null||header==null)return;
  int minWidth=Px(780),available=Math.Max(minWidth,scroll.ClientSize.Width-Px(24));
  foreach(Control card in content.Controls)if(card.Width!=available)card.Width=available;
  scroll.AutoScrollMinSize=new Size(minWidth+Px(16),0);
 }
 void FitWindow(){
  if(!IsHandleCreated)return;
  Rectangle area=Screen.FromControl(this).WorkingArea;
  int width=Math.Min(ClientSize.Width,area.Width),height=Math.Min(ClientSize.Height,area.Height);
  if(width!=ClientSize.Width||height!=ClientSize.Height)ClientSize=new Size(width,height);
  Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));
 }
 void BuildSidebar(Panel root){
  sidebar=new Panel{Dock=DockStyle.Left,Width=sidebarOpen?176:56,BackColor=Color.FromArgb(16,16,16),Padding=new Padding(8,12,8,12)};
  root.Controls.Add(sidebar);
  sidebar.Paint+=(s,e)=>{using(var pen=new Pen(Color.FromArgb(62,59,55)))e.Graphics.DrawRectangle(pen,0,0,sidebar.Width-1,sidebar.Height-1);};
  navToggle=PlaceButton(sidebar,"≡",9,10,38,false);navToggle.Click+=(s,e)=>ToggleSidebar();
  navCaption=LabelAt(sidebar,"// MENU_",57,16,112);navCaption.Font=new Font("Consolas",9);
  navHome=PlaceButton(sidebar,host?"◉  Трансляция":"◉  Подключение",9,61,158,true);navHome.Click+=(s,e)=>Navigate(false);
  navComponents=PlaceButton(sidebar,"▣  Компоненты",9,103,158,false);navComponents.Click+=(s,e)=>Navigate(true);
  navFoot=new Label{Text="AERVUE / LAN",Font=new Font("Consolas",9),ForeColor=Dim,AutoSize=false,TextAlign=ContentAlignment.BottomLeft,Anchor=AnchorStyles.Bottom|AnchorStyles.Left};
  navFoot.SetBounds(11,sidebar.Height-38,150,28);sidebar.Controls.Add(navFoot);
  UpdateSidebar();
 }
 void UpdateSidebar(){
  navCaption.Visible=sidebarOpen;navFoot.Visible=sidebarOpen;
  navHome.Text=sidebarOpen?(host?"◉  Трансляция":"◉  Подключение"):"◉";
  navComponents.Text=sidebarOpen?"▣  Компоненты":"▣";
  navHome.Width=navComponents.Width=Px(sidebarOpen?158:38);
  navToggle.Text=sidebarOpen?"≡":"»";
  navTips.SetToolTip(navToggle,sidebarOpen?"Свернуть меню":"Развернуть меню");navTips.SetToolTip(navHome,host?"Трансляция":"Подключение");navTips.SetToolTip(navComponents,"Компоненты");
 }
 void ToggleSidebar(){
  sidebarOpen=!sidebarOpen;int target=Px(sidebarOpen?176:56);int change=target-sidebar.Width;
  SuspendLayout();sidebar.Width=target;ClientSize=new Size(ClientSize.Width+change,ClientSize.Height);UpdateSidebar();ResumeLayout(true);FitWindow();LayoutCards();
  settings.Set("sidebar",sidebarOpen?"1":"0");SaveSettings();
 }
 void Navigate(bool showComponents){
  componentsPage=showComponents;
  if(content!=null)foreach(Control card in content.Controls)card.Visible=(card==components)==showComponents;
  if(thumbnail!=IntPtr.Zero&&showComponents){var hidden=new Native.Thumbnail{Flags=8,Visible=false};Native.DwmUpdateThumbnailProperties(thumbnail,ref hidden);}
  navHome.BackColor=showComponents?Field:accent;navHome.ForeColor=showComponents?TextColor:Bg;
  navComponents.BackColor=showComponents?accent:Field;navComponents.ForeColor=showComponents?Bg:TextColor;
  if(scroll!=null){scroll.AutoScrollPosition=Point.Empty;LayoutCards();}
 }
 void BuildComponents(){
  components=AddSection("КОМПОНЕНТЫ / ОБСЛУЖИВАНИЕ",300);
  var title=new Label{Text="Готовность системы",Font=new Font("Segoe UI",18,FontStyle.Bold),Location=new Point(14,28),AutoSize=true};components.Controls.Add(title);
  runtime.SetBounds(14,67,720,26);runtime.ForeColor=Dim;components.Controls.Add(runtime);
  ffmpegStatus=LabelAt(components,"FFmpeg",14,100,720);
  ffplayStatus=LabelAt(components,"FFplay",14,126,720);
  LabelAt(components,"● Windows  •  .NET Framework / D3D11 / Firewall",14,152,720);
  repair=PlaceButton(components,"Установить / восстановить всё",14,190,290,true);repair.Click+=async(s,e)=>await Repair();
  var firewall=PlaceButton(components,"Разрешить LAN",314,190,178,false);firewall.Click+=async(s,e)=>await EnableFirewall();
  var guide=LabelAt(components,"Установка FFmpeg и FFplay из проверенного архива. Правила трансляции и автообнаружения ограничены частной сетью.",14,243,730);guide.Height=42;
 }
 void StartDiscovery(){
  try{
   discovery=new Discovery(host,()=> (host&&running?"1":"0")+"|"+(host||String.IsNullOrWhiteSpace(discoveryName)?Environment.MachineName:discoveryName).Replace("|","/"),
    peer=>Ui(()=>{peers[peer.InstanceId+"|"+peer.Address]=peer;UpdateDiscovery();}));
  }catch(Exception ex){Info("Обнаружение LAN: "+ex.Message);}
 }
 void SelectDiscovered(){
  if(running)return;
  var peer=discoveredHosts.SelectedItem as DiscoveredPeer;if(peer!=null){address.Text=peer.Address.ToString();Info(peer.Ready?"Host готов к запросу":"Host найден. Запустите трансляцию на нём.");}
 }
 void UpdateDiscovery(){
  var stale=new List<string>();foreach(var item in peers)if((DateTime.UtcNow-item.Value.Seen).TotalSeconds>7)stale.Add(item.Key);
  foreach(string key in stale)peers.Remove(key);
  var unique=new Dictionary<string,DiscoveredPeer>();
  foreach(var candidate in peers.Values){
   DiscoveredPeer previous;
   if(!unique.TryGetValue(candidate.InstanceId,out previous)||IPAddress.IsLoopback(candidate.Address)||(!IPAddress.IsLoopback(previous.Address)&&candidate.Seen>previous.Seen))unique[candidate.InstanceId]=candidate;
  }
  if(host){
   if(discoveryLabel==null)return;var names=new List<string>();
   foreach(var item in unique.Values)names.Add(item.Name+" / "+item.Address);
   discoveryLabel.Text=names.Count==0?"Поиск Client в локальной сети…":"В сети: "+String.Join("   ·   ",names.ToArray());navTips.SetToolTip(discoveryLabel,discoveryLabel.Text);return;
  }
  if(discoveredHosts==null||discoveredHosts.DroppedDown)return;
  var ordered=new List<DiscoveredPeer>(unique.Values);ordered.Sort((a,b)=>{int ready=b.Ready.CompareTo(a.Ready);return ready!=0?ready:String.Compare(a.Address.ToString(),b.Address.ToString(),StringComparison.Ordinal);});
  string selectedIp=(discoveredHosts.SelectedItem as DiscoveredPeer)==null?"":((DiscoveredPeer)discoveredHosts.SelectedItem).Address.ToString();
  bool changed=discoveredHosts.Items.Count!=Math.Max(1,ordered.Count)||(ordered.Count==0&&discoveredHosts.Items.Count==1&&discoveredHosts.Items[0] is DiscoveredPeer);
  if(!changed&&ordered.Count>0)for(int i=0;i<ordered.Count;i++)if(discoveredHosts.Items[i].ToString()!=ordered[i].ToString()){changed=true;break;}
  if(!changed)return;
  discoveredHosts.BeginUpdate();discoveredHosts.Items.Clear();int index=0;
  if(ordered.Count==0)discoveredHosts.Items.Add("Поиск в локальной сети…");
  else foreach(var peer in ordered){if(peer.Address.ToString()==selectedIp)index=discoveredHosts.Items.Count;discoveredHosts.Items.Add(peer);}
  discoveredHosts.SelectedIndex=index;discoveredHosts.EndUpdate();discoveredHosts.Invalidate();
 }
 void BuildHost(){
  var p=AddSection("ИСТОЧНИК / WINDOWS GRAPHICS CAPTURE",244);
  windows=Combo(p,14,28,550,new string[0],"");windows.AccessibleName="Окно захвата";windows.SelectionChangeCommitted+=(s,e)=>SelectWindow();
  var refresh=PlaceButton(p,"Обновить окна",575,25,180,false);refresh.Click+=(s,e)=>RefreshWindows();
  preview=new Panel{BackColor=Bg};preview.Paint+=(sender,args)=>{
   using(var pen=new Pen(Color.FromArgb(31,30,29)))for(int x=0;x<preview.Width;x+=22)args.Graphics.DrawLine(pen,x,0,x,preview.Height);
   using(var pen=new Pen(Color.FromArgb(31,30,29)))for(int y=0;y<preview.Height;y+=22)args.Graphics.DrawLine(pen,0,y,preview.Width,y);
  };preview.SetBounds(14,68,740,162);p.Controls.Add(preview);
  var hint=new Label{Text="ВЫБЕРИТЕ ОКНО ДЛЯ ПРЕДПРОСМОТРА",AutoSize=true,ForeColor=Dim,BackColor=Bg,Font=new Font("Consolas",10),Location=new Point(174,69)};preview.Controls.Add(hint);previewHint=hint;
  var q=AddSection("КАЧЕСТВО ПОТОКА",96);
  LabelAt(q,"Разрешение",14,25,150);res=Combo(q,14,51,142,new[]{"720p","1080p","1440p"},settings.Get("res","1080p"));
  LabelAt(q,"FPS",176,25,110);fps=Combo(q,176,51,100,new[]{"30","60","120"},settings.Get("fps","60"));
  LabelAt(q,"Битрейт · Мбит/с",296,25,142);bitrate=Number(q,296,51,132,2,80,IntSetting("bitrate",12));
  LabelAt(q,"Кодировщик",448,25,250);codec=Combo(q,448,51,306,new[]{"NVIDIA NVENC","CPU / x264"},settings.Get("codec","NVIDIA NVENC"));
  var n=AddSection("СЕТЬ / ПОДКЛЮЧЕНИЕ",171);
  var ipLabel=LabelAt(n,"IP  "+Network.Addresses()+"   •   TCP 47920 / UDP 47921",14,25,740);navTips.SetToolTip(ipLabel,ipLabel.Text);
  start=PlaceButton(n,"Запустить Host",14,53,172,true);start.Click+=(s,e)=>StartHost();
  stop=PlaceButton(n,"Остановить",195,53,145,false);stop.Enabled=false;stop.Click+=(s,e)=>StopSession();
  accept=PlaceButton(n,"Принять",350,53,115,true);accept.Enabled=false;accept.Click+=(s,e)=>Respond(true);
  reject=PlaceButton(n,"Отклонить",474,53,120,false);reject.Enabled=false;reject.Click+=(s,e)=>Respond(false);
  var kick=PlaceButton(n,"Отключить",605,53,149,false);kick.Click+=(s,e)=>DisconnectPeer();
  var msg=LabelAt(n,"Ожидание запуска Host",14,95,740);peerLabel=msg;discoveryLabel=LabelAt(n,"Поиск Client в локальной сети…",14,126,740);discoveryLabel.AutoEllipsis=true;
 }
 Label peerLabel;
 void RefreshWindows(){
  if(running)return;IntPtr old=selected==null?IntPtr.Zero:selected.Handle;windows.Items.Clear();
  foreach(var w in Native.Windows())windows.Items.Add(w);
  if(windows.Items.Count>0){windows.SelectedIndex=0;foreach(Target t in windows.Items)if(t.Handle==old)windows.SelectedItem=t;}
  SelectWindow();
 }
 void SelectWindow(){
  if(thumbnail!=IntPtr.Zero){Native.DwmUnregisterThumbnail(thumbnail);thumbnail=IntPtr.Zero;}
  selected=windows.SelectedItem as Target;previewHint.Visible=true;if(selected==null||!Native.Valid(selected))return;
  if(Native.DwmRegisterThumbnail(Handle,selected.Handle,out thumbnail)==0){previewHint.Visible=false;UpdateThumbnail();}
 }
 void UpdateThumbnail(){
  if(thumbnail==IntPtr.Zero||preview==null||componentsPage)return;
  var viewport=content.Parent;
  if(viewport!=null&&!viewport.ClientRectangle.Contains(new Rectangle(viewport.PointToClient(preview.PointToScreen(Point.Empty)),preview.Size))){
   var hidden=new Native.Thumbnail{Flags=8,Visible=false};Native.DwmUpdateThumbnailProperties(thumbnail,ref hidden);return;
  }
  Size size;if(Native.DwmQueryThumbnailSourceSize(thumbnail,out size)!=0||size.Width<1||size.Height<1)return;
  double scale=Math.Min((double)preview.Width/size.Width,(double)preview.Height/size.Height);
  int w=(int)(size.Width*scale),h=(int)(size.Height*scale);
  Point pos=PointToClient(preview.PointToScreen(new Point((preview.Width-w)/2,(preview.Height-h)/2)));
  var props=new Native.Thumbnail{Flags=1|4|8|16,Opacity=255,Visible=true,ClientOnly=false,Destination=new Native.Rect{L=pos.X,T=pos.Y,R=pos.X+w,B=pos.Y+h}};
  Native.DwmUpdateThumbnailProperties(thumbnail,ref props);
 }
 void BuildClient(){
  var p=AddSection("СОЕДИНЕНИЕ",200);
  LabelAt(p,"IPv4-адрес Host",14,25,200);address=TextAt(p,14,53,250,settings.Get("ip","127.0.0.1"));
  start=PlaceButton(p,"Подключиться",278,49,166,true);start.Click+=(s,e)=>StartClient();
  stop=PlaceButton(p,"Отключиться",454,49,147,false);stop.Enabled=false;stop.Click+=(s,e)=>StopSession();
  reconnect=new DarkCheckBox{Accent=accent,Text="Автоматически переподключаться",ForeColor=TextColor,Checked=settings.Get("reconnect","1")=="1",AutoSize=true,Location=new Point(14,100)};p.Controls.Add(reconnect);
  LabelAt(p,"Найденные Host",14,130,200);discoveredHosts=Combo(p,14,154,535,new[]{"Поиск в локальной сети…"},"Поиск в локальной сети…");
  discoveredHosts.AccessibleName="Найденные Host";discoveredHosts.SelectionChangeCommitted+=(s,e)=>SelectDiscovered();
  var useHost=PlaceButton(p,"Использовать",560,151,194,false);useHost.Click+=(s,e)=>SelectDiscovered();
  var q=AddSection("ПРОФИЛЬ / ОКНО ПРОСМОТРА",157);
  avatar=new PictureBox{BackColor=Field,SizeMode=PictureBoxSizeMode.Zoom};avatar.SetBounds(14,31,76,76);q.Controls.Add(avatar);avatar.Image=CreateProfileMark();LoadAvatar(settings.Get("icon",""));
  var icon=PlaceButton(q,"Иконка",14,115,76,false);icon.Click+=(s,e)=>ChooseIcon();
  LabelAt(q,"Название профиля",104,25,190);profile=TextAt(q,104,50,275,settings.Get("profile","Observer"));profile.MaxLength=40;discoveryName=profile.Text;profile.TextChanged+=(s,e)=>discoveryName=profile.Text;
  LabelAt(q,"Режим отображения",396,25,176);appearance=Combo(q,396,50,180,new[]{"Оконный","Без рамки","Полный экран"},settings.Get("appearance","Оконный"));
  LabelAt(q,"Декодирование",104,91,200);decoder=Combo(q,104,115,275,new[]{"Vulkan / аппаратное","SDL / OBS (software)"},settings.Get("decoder","Vulkan / аппаратное"));
  var color=PlaceButton(q,"Цвет акцента",396,112,180,false);color.Click+=(s,e)=>{using(var dialog=new ColorDialog{Color=accent})if(dialog.ShowDialog()==DialogResult.OK){accent=dialog.Color;settings.Set("accent",ColorTranslator.ToHtml(accent));start.BackColor=accent;state.ForeColor=accent;stressStart.BackColor=accent;repair.BackColor=accent;((DarkCheckBox)reconnect).Accent=accent;reconnect.Invalidate();Navigate(componentsPage);SaveSettings();}};
  var keys=LabelAt(q,"F — полный экран"+Environment.NewLine+"Q — закрыть",585,50,180);keys.Height=46;
  var t=AddSection("ТЕСТ НАГРУЗКИ / ЛОКАЛЬНЫЙ",122);
  LabelAt(t,"RAM, МБ (добавочная)",14,25,175);ram=Number(t,14,50,165,0,2048,0,64);
  LabelAt(t,"CPU, % системы",196,25,130);cpu=Number(t,196,50,125,0,30,0,5);
  stressStart=PlaceButton(t,"Начать тест",340,50,160,true);stressStart.Click+=(s,e)=>StartStress();
  stressStop=PlaceButton(t,"СТОП",510,50,120,false);stressStop.Enabled=false;stressStop.Click+=(s,e)=>StopStress();
  LabelAt(t,"Лимит: 2 ГБ / 30% CPU / 60 секунд. Резерв свободной RAM ≥ 3 ГБ.",14,91,740);
 }
 Bitmap CreateProfileMark(){return BrandMark.Load();}
 void LoadAvatar(string path){try{if(File.Exists(path))using(var img=Image.FromFile(path)){var previous=avatar.Image;avatar.Image=new Bitmap(img);if(previous!=null)previous.Dispose();}}catch{}}
 void ChooseIcon(){using(var dlg=new OpenFileDialog{Filter="Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.ico"})if(dlg.ShowDialog()==DialogResult.OK){if(new FileInfo(dlg.FileName).Length>10*1024*1024){Info("Иконка: максимум 10 МБ");return;}LoadAvatar(dlg.FileName);try{
     string dir=Environment.GetEnvironmentVariable("AERVUE_SETTINGS_DIR");if(String.IsNullOrEmpty(dir))dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Aervue");Directory.CreateDirectory(dir);
     string target=Path.Combine(dir,"profile.png");using(var original=Image.FromFile(dlg.FileName))using(var icon=new Bitmap(original,new Size(128,128)))icon.Save(target,System.Drawing.Imaging.ImageFormat.Png);
     settings.Set("icon",target);LoadAvatar(target);SaveSettings();
    }catch(Exception ex){Info("Иконка: "+ex.Message);}}}
 async Task EnableFirewall(){
  if(!host&&!Ready){Info("Сначала установите компоненты");return;}
  string executable=host?Application.ExecutablePath:Engine("ffplay");
  string name="Aervue "+(host?"Host TCP":"Client UDP");
  string discoveryRule="Aervue "+(host?"Host Discovery":"Client Discovery");
  Func<string,string> quote=value=>"'"+value.Replace("'","''")+"'";
  string netsh="& "+quote(Path.Combine(Environment.SystemDirectory,"netsh.exe"))+" advfirewall firewall add rule ";
  string script=netsh+quote("name="+name)+" dir=in action=allow "+quote("program="+executable)+" protocol="+(host?"TCP localport=47920":"UDP localport=47921")+" profile=private remoteip=localsubnet enable=yes; if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}; "+
   netsh+quote("name="+discoveryRule)+" dir=in action=allow "+quote("program="+Application.ExecutablePath)+" protocol=UDP localport="+(host?Discovery.HostPort:Discovery.ClientPort)+" profile=private remoteip=localsubnet enable=yes; exit $LASTEXITCODE";
  try{
   string shell=Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
   var startInfo=new ProcessStartInfo(shell,"-NoProfile -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script))){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
   using(var process=Process.Start(startInfo)){
    await Task.Run(()=>process.WaitForExit());
    Info(process.ExitCode==0?"Правила частной сети и обнаружения добавлены":"Брандмауэр: код "+process.ExitCode);
   }
  }catch(Exception ex){Info("Брандмауэр: "+ex.Message);}
 }
 void UpdateRuntime(){
  runtime.Text=Ready?"● Все компоненты установлены":"○ Компоненты отсутствуют — требуется установка";
  ffmpegStatus.Text=(File.Exists(Engine("ffmpeg"))?"●":"○")+"  FFmpeg  /  Windows Graphics Capture · H.264";
  ffplayStatus.Text=(File.Exists(Engine("ffplay"))?"●":"○")+"  FFplay  /  Vulkan Video · SDL renderer";
 }
 async Task Repair(){
  if(running){Info("Остановите соединение перед обновлением");return;}
  repair.Enabled=false;Info("Загрузка компонентов…");
  try{
   await Task.Run(()=>{
    string temp=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".install");Directory.CreateDirectory(temp);
    string zip=Path.Combine(temp,"ffmpeg.zip");
    using(var web=new WebClient()){System.Net.ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;web.DownloadFile("https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-12-18-12-47/ffmpeg-N-130238-gbd505dec27-win64-gpl.zip",zip);}
    using(var sha=System.Security.Cryptography.SHA256.Create())using(var fs=File.OpenRead(zip)){
     string digest=BitConverter.ToString(sha.ComputeHash(fs)).Replace("-","").ToLowerInvariant();
     if(digest!="053c0fc56bb5184ec3b19a689de628e89557b006759fe9ccf449f5e885ca7bc8")throw new IOException("SHA-256 не совпадает");
    }
    string unpack=Path.Combine(temp,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(unpack);
    System.IO.Compression.ZipFile.ExtractToDirectory(zip,unpack);
    Directory.CreateDirectory(EngineDir);
    foreach(string name in new[]{"ffmpeg.exe","ffplay.exe"})File.Copy(Directory.GetFiles(unpack,name,SearchOption.AllDirectories)[0],Path.Combine(EngineDir,name),true);
    File.Copy(Directory.GetFiles(unpack,"LICENSE.txt",SearchOption.AllDirectories)[0],Path.Combine(EngineDir,"FFmpeg-LICENSE.txt"),true);
    Directory.Delete(unpack,true);File.Delete(zip);
   });Info("Компоненты готовы");
  }catch(Exception ex){Info("Ошибка: "+ex.Message);}
  finally{repair.Enabled=true;UpdateRuntime();}
 }
 void SaveSettings(){
  try{
   if(host){settings.Set("res",res.Text);settings.Set("fps",fps.Text);settings.Set("bitrate",bitrate.Value.ToString());settings.Set("codec",codec.Text);}
   else{settings.Set("ip",address.Text);settings.Set("profile",profile.Text);settings.Set("reconnect",reconnect.Checked?"1":"0");settings.Set("appearance",appearance.Text);settings.Set("decoder",decoder.Text);}
   settings.Set("sidebar",sidebarOpen?"1":"0");settings.Save();
  }catch{}
 }
 void Busy(bool active){start.Enabled=!active;stop.Enabled=active;repair.Enabled=!active;
  if(host){windows.Enabled=!active;res.Enabled=!active;fps.Enabled=!active;bitrate.Enabled=!active;codec.Enabled=!active;}else{address.Enabled=!active;profile.Enabled=!active;appearance.Enabled=!active;decoder.Enabled=!active;}}
 bool CheckEngine(){if(!Ready){Info("Сначала установите компоненты");Navigate(true);return false;}return true;}
 void StartHost(){
  if(!CheckEngine()||!Native.Valid(selected)){Info("Выберите доступное окно и проверьте компоненты");return;}
  int height=int.Parse(res.Text.TrimEnd('p')),rate=int.Parse(fps.Text),mb=(int)bitrate.Value;
  int width=height==720?1280:height==1080?1920:2560;bool hw=codec.SelectedIndex==0;Target target=selected;
  try{listener=new TcpListener(IPAddress.Any,Network.ControlPort);listener.Start(4);}catch(Exception ex){Info(ex.Message);return;}
  SaveSettings();running=true;int id=++generation;Busy(true);Status("HOST АКТИВЕН");peerLabel.Text="Ожидание запроса • "+Network.Addresses();TcpListener server=listener;
  Task.Run(()=>HostLoop(server,id,target,width,height,rate,mb,hw));
 }
 bool Active(int id){return running&&generation==id&&!closing;}
 void HostLoop(TcpListener server,int id,Target target,int width,int height,int rate,int mb,bool hw){
  while(Active(id)){
   TcpClient peer=null;ManualResetEventSlim answer=null;
   try{
    peer=server.AcceptTcpClient();IPAddress ip=((IPEndPoint)peer.Client.RemoteEndPoint).Address;
    if(!Network.Local(ip)){peer.Close();continue;}
    lock(netLock){if(!Active(id)){peer.Close();return;}connection=peer;}
    peer.NoDelay=true;peer.ReceiveTimeout=5000;peer.SendTimeout=5000;NetworkStream stream=peer.GetStream();
    string request=Network.Read(stream);if(!request.StartsWith("CS2/1 HELLO "))throw new IOException("Неизвестный протокол");
    string name=request.Substring(12);answer=new ManualResetEventSlim(false);lock(netLock){decision=answer;approved=false;}
    Network.Write(stream,"WAIT");
    Ui(()=>{if(Active(id)){peerLabel.Text="Запрос: "+ip+" / "+name;accept.Enabled=reject.Enabled=true;Status("ЗАПРОС ПОДКЛЮЧЕНИЯ");}});
    if(!answer.Wait(60000)||!approved||!Active(id)){Network.Write(stream,"DENY");continue;}
    if(!Native.Valid(target))throw new IOException("Выбранное окно закрыто");
    Network.Write(stream,"OK");Ui(()=>{peerLabel.Text="Клиент: "+ip+" / "+name;Status("ТРАНСЛЯЦИЯ");});
    Thread.Sleep(500);
    string src="gfxcapture=hwnd="+target.Handle.ToInt64()+":max_framerate="+rate+":width="+width+":height="+height+":resize_mode=scale_aspect:display_border=1:capture_cursor=0:dup_frames=1";
    string enc=hw?"-c:v h264_nvenc -preset p1 -tune ull -rc cbr -zerolatency 1 -bf 0":"-c:v libx264 -preset ultrafast -tune zerolatency -bf 0";
    string args="-hide_banner -nostdin -loglevel warning -stats_period 1 -progress pipe:1 -f lavfi -i "+src+(hw?"":" -vf hwdownload,format=bgra,format=yuv420p")+" -an "+enc+" -r "+rate+" -g "+Math.Max(15,rate/2)+" -b:v "+mb+"M -maxrate "+mb+"M -bufsize "+(mb*500)+"k -flush_packets 1 -muxdelay 0 -muxpreload 0 -f mpegts udp://"+ip+":"+Network.VideoPort+"?pkt_size=1316";
    Process proc=Launch("ffmpeg",args,true,false);
    lock(netLock){if(!Active(id)){Kill(proc);return;}media=proc;}
    while(Active(id)&&!proc.HasExited&&Native.Valid(target)){
     if(Network.Read(stream)!="PING")break;Network.Write(stream,"PONG");
    }
    if(proc.HasExited)Info("Кодировщик завершился: "+lastMedia);
   }catch(Exception ex){if(Active(id))Info(ex.Message);}
   finally{
    if(peer!=null)peer.Close();lock(netLock){if(connection==peer){connection=null;Kill(media);media=null;}if(decision==answer)decision=null;}
    if(answer!=null)answer.Dispose();
    Ui(()=>{if(Active(id)){accept.Enabled=reject.Enabled=false;peerLabel.Text="Ожидание запроса • "+Network.Addresses();Status("HOST АКТИВЕН");}});
   }
  }
 }
 void Respond(bool allow){lock(netLock){approved=allow;if(decision!=null)decision.Set();}accept.Enabled=reject.Enabled=false;}
 void DisconnectPeer(){lock(netLock){approved=false;if(decision!=null)decision.Set();if(connection!=null)connection.Close();Kill(media);}}
 void StartClient(){
  IPAddress ip;if(!CheckEngine()||!IPAddress.TryParse(address.Text.Trim(),out ip)||!Network.Local(ip)){Info("Укажите локальный IPv4-адрес");return;}
  SaveSettings();string name=profile.Text.Replace("\r","").Replace("\n","");string mode=appearance.Text;bool hardware=decoder.SelectedIndex==0,auto=reconnect.Checked;
  running=true;int id=++generation;Busy(true);Task.Run(()=>ClientLoop(id,ip,name,mode,hardware,auto));
 }
 void ClientLoop(int id,IPAddress ip,string name,string mode,bool hardware,bool auto){
  while(Active(id)){
   TcpClient peer=null;Process proc=null;bool denied=false;
   try{
    Status("ПОДКЛЮЧЕНИЕ");peer=new TcpClient(AddressFamily.InterNetwork);lock(netLock){if(!Active(id))return;connection=peer;}
    var connect=peer.BeginConnect(ip,Network.ControlPort,null,null);if(!connect.AsyncWaitHandle.WaitOne(4000))throw new IOException("Host недоступен");peer.EndConnect(connect);
    peer.NoDelay=true;peer.ReceiveTimeout=65000;peer.SendTimeout=5000;var stream=peer.GetStream();
    Network.Write(stream,"CS2/1 HELLO "+name);if(Network.Read(stream)!="WAIT")throw new IOException("Неверный ответ Host");
    Status("ОЖИДАНИЕ ПОДТВЕРЖДЕНИЯ");string result=Network.Read(stream);
    if(result!="OK"){denied=true;Info("Host отклонил запрос / истёк таймаут");break;}
    peer.ReceiveTimeout=5000;
    string title="Aervue Client - "+name.Replace("\u0022","'").Replace("\\","/");
    string flags=mode=="Полный экран"?" -fs":mode=="Без рамки"?" -noborder":"";
    string args="-hide_banner -loglevel "+(String.IsNullOrEmpty(Environment.GetEnvironmentVariable("AERVUE_MEDIA_LOG_DIR"))?"warning":"verbose")+" -fflags nobuffer -flags low_delay -framedrop -an -probesize 65536 -analyzeduration 100000 -sync ext -window_title \""+title+"\" -x 960 -y 540"+flags+(hardware?" -hwaccel vulkan":"")+" -f mpegts \"udp://0.0.0.0:"+Network.VideoPort+"?sources="+ip+"&fifo_size=1024&overrun_nonfatal=1&timeout=7000000\"";
    proc=Launch("ffplay",args,false,!hardware);lock(netLock){if(!Active(id)){Kill(proc);return;}media=proc;}
    Status("ПРОСМОТР");Info("F — полный экран · Q — закрыть");
    while(Active(id)){
     if(proc.HasExited){
      int exit=proc.ExitCode;bool failed=mediaFailed||exit!=0;
      proc.WaitForExit();lock(netLock){if(media==proc)media=null;}
      if(hardware&&failed){
       hardware=false;Info("Vulkan: сбой "+exit+". Переключение на SDL.");
       Thread.Sleep(1200);
       if(!Active(id))return;
       proc=Launch("ffplay",args.Replace(" -hwaccel vulkan",""),false,true);
       lock(netLock){if(!Active(id)){Kill(proc);return;}media=proc;}
      }else{denied=!failed;break;}
     }
     Network.Write(stream,"PING");if(Network.Read(stream)!="PONG")throw new IOException("Потеря соединения");
     Thread.Sleep(1050);
    }
   }catch(Exception ex){if(Active(id))Info(ex.Message);}
   finally{Kill(proc);if(peer!=null)peer.Close();lock(netLock){if(connection==peer){connection=null;media=null;}}}
   if(!auto||denied||!Active(id))break;
   Status("ПЕРЕПОДКЛЮЧЕНИЕ");for(int i=0;i<20&&Active(id);i++)Thread.Sleep(100);
  }
  Ui(()=>{if(Active(id))StopSession();});
 }
 Process Launch(string exe,string args,bool progress,bool sdl){
  lastMedia="";mediaStats="";mediaFailed=false;var info=new ProcessStartInfo(Engine(exe),args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=progress,WorkingDirectory=EngineDir};
  if(sdl)info.EnvironmentVariables["SDL_RENDER_DRIVER"]="software";
  var p=new Process{StartInfo=info,EnableRaisingEvents=true};
  p.ErrorDataReceived+=(s,e)=>{if(!String.IsNullOrEmpty(e.Data)){lastMedia=e.Data;string low=e.Data.ToLowerInvariant();if(low.Contains("bind failed")||low.Contains("timed out")||low.Contains("error opening input")||low.Contains("failed to initialize")||low.Contains("i/o error")||low.Contains("error number"))mediaFailed=true;string logDir=Environment.GetEnvironmentVariable("AERVUE_MEDIA_LOG_DIR");if(!String.IsNullOrEmpty(logDir))try{Directory.CreateDirectory(logDir);File.AppendAllText(Path.Combine(logDir,exe+".log"),e.Data+Environment.NewLine);}catch{}}};
  if(progress)p.OutputDataReceived+=(s,e)=>{if(e.Data!=null&&e.Data.StartsWith("fps="))mediaStats=e.Data;};
  p.Start();p.BeginErrorReadLine();if(progress)p.BeginOutputReadLine();return p;
 }
 static void Kill(Process p){if(p==null)return;try{if(!p.HasExited){p.Kill();p.WaitForExit(1500);}}catch{}}
 void StopSession(){
  running=false;++generation;
  lock(netLock){approved=false;if(decision!=null)decision.Set();if(connection!=null){connection.Close();connection=null;}if(listener!=null){listener.Stop();listener=null;}Kill(media);media=null;}
  Busy(false);Status("ГОТОВ");if(host){accept.Enabled=reject.Enabled=false;peerLabel.Text="Ожидание запуска Host";}SaveSettings();
 }
 void StartStress(){
  if(stressTask!=null&&!stressTask.IsCompleted)return;
  var info=new ComputerInfo();int mb=(int)Math.Min((int)ram.Value,Math.Max(0,(long)(info.AvailablePhysicalMemory/1048576)-3072));int pct=(int)cpu.Value;
  stressCancel=new CancellationTokenSource();CancellationToken token=stressCancel.Token;stressCancel.CancelAfter(60000);
  stressStart.Enabled=false;stressStop.Enabled=true;Info("Тест: "+mb+" МБ / "+pct+"% CPU");
  stressTask=Task.Run(()=>{
   var blocks=new List<byte[]>();var workers=new List<Task>();
   try{
    for(int i=0;i<mb&&!token.IsCancellationRequested;i+=16){
     if(new ComputerInfo().AvailablePhysicalMemory<3UL*1024*1024*1024)break;
     var block=new byte[Math.Min(16,mb-i)*1024*1024];for(int j=0;j<block.Length;j+=4096)block[j]=1;blocks.Add(block);
    }
    int logical=Environment.ProcessorCount;double cores=logical*pct/100.0;int count=(int)Math.Ceiling(cores);
    for(int i=0;i<count;i++){int duty=(int)(100*Math.Min(1,cores-i));workers.Add(Task.Factory.StartNew(()=>{
     Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;
     while(!token.IsCancellationRequested){var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<duty&&!token.IsCancellationRequested)Thread.SpinWait(250);token.WaitHandle.WaitOne(Math.Max(1,100-duty));}
    },token,TaskCreationOptions.LongRunning,TaskScheduler.Default));}
    token.WaitHandle.WaitOne();try{Task.WaitAll(workers.ToArray());}catch{}
   }catch(Exception ex){Info(ex.Message);}
   finally{blocks.Clear();GC.Collect();Ui(()=>{stressStart.Enabled=true;stressStop.Enabled=false;Info("Тест нагрузки завершён");});}
  });
 }
 void StopStress(){if(stressCancel!=null)stressCancel.Cancel();}
 void Tick(){
  try{
   if(host)UpdateThumbnail();UpdateDiscovery();
   var proc=Process.GetCurrentProcess();DateTime now=DateTime.UtcNow;double elapsed=(now-lastMeasure).TotalMilliseconds;
   TimeSpan cpuTime=proc.TotalProcessorTime;double pct=(cpuTime-lastCpu).TotalMilliseconds/Math.Max(1,elapsed)/Environment.ProcessorCount*100;lastCpu=cpuTime;lastMeasure=now;
   long memory=proc.WorkingSet64;Process current;lock(netLock)current=media;
   if(current!=null&&!current.HasExited){
    memory+=current.WorkingSet64;
    TimeSpan mediaCpu=current.TotalProcessorTime;
    if(lastMediaPid==current.Id)pct+=(mediaCpu-lastMediaCpu).TotalMilliseconds/Math.Max(1,elapsed)/Environment.ProcessorCount*100;
    lastMediaPid=current.Id;lastMediaCpu=mediaCpu;
   }else{lastMediaPid=0;lastMediaCpu=TimeSpan.Zero;}
   metrics.Text=String.Format("RAM {0} МБ · CPU {1:0}% {2}",memory/1048576,Math.Max(0,pct),mediaStats);
   if(host&&running&&!Native.Valid(selected)){Info("Окно закрыто");StopSession();}
  }catch{}
 }
}
}
