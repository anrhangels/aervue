using System;
using System.Drawing;
using System.Windows.Forms;
class Pattern:Form {
 int n; Timer tick=new Timer();
 public Pattern(){Text="Aervue Local Test Pattern";Size=new Size(850,500);DoubleBuffered=true;tick.Interval=16;tick.Tick+=(s,e)=>{n++;Invalidate();};tick.Start();}
 protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(Color.DarkSlateBlue);using(var b=new SolidBrush(Color.Wheat))e.Graphics.FillRectangle(b,(n*9)%700,75,120,120);e.Graphics.DrawString("Aervue Capture Test "+n,new Font("Consolas",32),Brushes.White,20,20);}
 [STAThread] static void Main(){Application.EnableVisualStyles();Application.Run(new Pattern());}
}


