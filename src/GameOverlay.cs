using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ReWindow
{
    // A short history of measured frame rates. Gaps stay empty when the
    // game stops presenting frames or the statistics provider disconnects.
    internal sealed class FrameTrace : FrameworkElement
    {
        const int Limit=30;
        readonly List<int?> rates=new List<int?>(Limit);
        readonly Pen stroke=new Pen(UI.Brush("#8BEEE0"),1.6) { LineJoin=PenLineJoin.Round };
        GameSample last;
        internal void Add(GameSample sample)
        {
            if(sample==last) return;
            last=sample;
            if(rates.Count==Limit) rates.RemoveAt(0);
            rates.Add(sample.Fps);
            InvalidateVisual();
        }
        internal void Reset() {last=null;rates.Clear();InvalidateVisual();}
        protected override void OnRender(DrawingContext dc)
        {
            if(ActualWidth<4 || ActualHeight<4 || rates.Count==0) return;
            int max=60;
            foreach(var fps in rates) if(fps.HasValue) max=Math.Max(max,fps.Value);
            Point? previous=null;
            double dx=ActualWidth/(Limit-1);
            for(int i=0;i<rates.Count;i++) {
                if(!rates[i].HasValue) {previous=null;continue;}
                double x=(Limit-rates.Count+i)*dx;
                double y=2+(ActualHeight-4)*(1-rates[i].Value/(double)max);
                var point=new Point(x,y);
                if(previous.HasValue) dc.DrawLine(stroke,previous.Value,point);
                previous=point;
            }
            if(previous.HasValue) dc.DrawEllipse(stroke.Brush,null,previous.Value,2,2);
        }
    }

    internal sealed class GameReadout : Decorator
    {
        internal const double HudWidth=236;
        internal static double HudHeight {get {return Profile.ShowPing?179:156;}}
        readonly TextBlock fps=UI.Text("—",23,"#A3F8E6",true);
        readonly TextBlock timing=UI.Text("",12,UI.Dim,true);
        readonly FrameTrace trace=new FrameTrace {Height=22,Margin=new Thickness(11,0,12,0)};
        readonly TextBlock ping=UI.Text("—",12,UI.Dim,true);
        readonly FrameworkElement pingRow;
        readonly TextBlock[] percent=new TextBlock[4],extra=new TextBlock[4];
        readonly ScaleTransform[] scales=new ScaleTransform[4];
        static readonly string[] Colors={"#BEA7FF","#89EADC","#F4ADDC","#91BEFF"};
        internal readonly GlassSurface Glass;
        internal GameReadout(bool embedded=false)
        {
            // Performance already sits on a glass popup. Draw its rim only,
            // so the user's tint is applied exactly once in either context.
            Border frame;
            if(embedded) frame=new Border {BorderBrush=GlassSurface.Edge,BorderThickness=new Thickness(1)};
            else frame=Glass=new GlassSurface(true,false);
            frame.CornerRadius=new CornerRadius(19);
            frame.Padding=new Thickness(13,8,13,9);
            var unit=UI.Text("FPS",11,"#ACEDDF",true);
            unit.Margin=new Thickness(5,6,0,0);
            var head=UI.Flexible(UI.Row(fps,unit),trace,timing);
            head.Height=32;
            var edge=UI.Box(null,"#29E6DCFF",0);
            edge.Height=1;edge.Margin=new Thickness(0,5,0,6);
            var net=UI.Text("PING",11,"#FFDA96",true);
            net.Width=40;
            pingRow=UI.Flexible(net,UI.Text(GameSensors.PingTarget,12,UI.Dim),ping);
            pingRow.Height=23;
            pingRow.Visibility=Profile.ShowPing?Visibility.Visible:Visibility.Collapsed;
            frame.Child=UI.Col(head,edge,Meter(0,"CPU"),Meter(1,"GPU"),Meter(2,"RAM"),Meter(3,"VRAM"),pingRow);
            Child=frame;
        }
        FrameworkElement Meter(int index,string label)
        {
            string color=Colors[index];
            var key=UI.Text(label,11,color,true);
            key.Width=40;
            var value=percent[index]=UI.Text("—",13,UI.Ink,true);
            value.Width=38;value.TextAlignment=TextAlignment.Right;
            var info=extra[index]=UI.Text("—",12,UI.Dim,true);
            info.Width=61;info.TextAlignment=TextAlignment.Right;
            var bar=UI.Box(null,color,2);
            bar.RenderTransform=scales[index]=new ScaleTransform(0,1);
            var track=UI.Box(bar,"#29F6EFFF",2);
            track.Height=4;track.Margin=new Thickness(10,0,3,0);
            var row=UI.Flexible(UI.Row(key,value),track,info);
            row.Height=23;
            return row;
        }
        static string Temperature(int? n) {return n.HasValue?n.Value+" °C":"—";}
        internal static string Capacity(double? used) {return used.HasValue?used.Value.ToString("0.0",CultureInfo.InvariantCulture)+" GB":"—";}
        void SetMeter(int i,int? amount,string detail)
        {
            percent[i].Text=amount.HasValue?amount+"%":"—";
            scales[i].ScaleX=amount.GetValueOrDefault()/100d;
            extra[i].Text=detail;
        }
        internal void Reset() {trace.Reset();}
        internal void Update(GameSample s)
        {
            fps.Text=s.Fps.HasValue?s.Fps.ToString():"—";
            timing.Text=s.FrameMs.HasValue?s.FrameMs.Value.ToString("0.0",CultureInfo.InvariantCulture)+" ms":"";
            trace.Add(s);
            SetMeter(0,s.CpuUsage,Temperature(s.CpuTemp));
            SetMeter(1,s.GpuUsage,Temperature(s.GpuTemp));
            SetMeter(2,s.RamUsage,Capacity(s.UsedRam));
            SetMeter(3,s.VramUsage,Capacity(s.UsedVram));
            pingRow.Visibility=Profile.ShowPing?Visibility.Visible:Visibility.Collapsed;
            ping.Text=!s.PingMs.HasValue?"—":s.PingMs.Value==0?"<1 ms":s.PingMs.Value+" ms";
        }
    }

    // A separate WPF tool window is needed when the bar is folded. It never
    // activates, takes mouse input, or draws inside the game's process.
    internal sealed class GameOverlay : Window
    {
        readonly GameReadout view=new GameReadout {Width=GameReadout.HudWidth,Height=GameReadout.HudHeight};
        readonly RevealMotion fade=new RevealMotion(1,0,false);
        internal readonly FrostLayer Frost;
        int lastPid;
        GameSample last;
        public GameOverlay()
        {
            Title="ReWindow performance";
            AllowsTransparency=true;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            ShowInTaskbar=false;ShowActivated=false;Focusable=false;Topmost=true;
            Background=Brushes.Transparent;IsHitTestVisible=false;
            fade.Child=new Viewbox {Child=view,Stretch=Stretch.Uniform};
            Content=fade;
            Frost=new FrostLayer(this,fade);
            Frost.SetPanes(view.Glass);
            SourceInitialized+=delegate {Windows.MakeHudClickThrough(this);};
        }
        internal void RefreshGlass()
        {
            view.Glass.InvalidateVisual();
            Frost.RefreshBlur();
        }
        internal static Rect Placement(Rect client,Rect dock,int corner)
        {
            const double margin=12;
            double factor=Math.Min(1,Math.Min((client.Width-2*margin)/GameReadout.HudWidth,
                (client.Height-2*margin)/GameReadout.HudHeight));
            if(factor<0.70) return Rect.Empty;
            double w=Math.Floor(GameReadout.HudWidth*factor),h=Math.Floor(GameReadout.HudHeight*factor);
            double x=(corner%2==0?client.Left+margin:client.Right-margin-w);
            double y=corner<2?client.Top+margin:client.Bottom-margin-h;
            var box=new Rect(Math.Round(x),Math.Round(y),w,h);
            if(!dock.IsEmpty && dock.IntersectsWith(box)) {
                double moved=corner<2?dock.Bottom+5:dock.Top-h-5;
                if(moved>=client.Top && moved+h<=client.Bottom) box.Y=Math.Round(moved);
            }
            return box;
        }
        internal void Display(Rect bounds,int pid,GameSample sample)
        {
            if(bounds.IsEmpty) {if(IsVisible) Hide();return;}
            if(lastPid!=pid) {view.Reset();lastPid=pid;}
            if(last!=sample || view.Height!=GameReadout.HudHeight) {
                view.Height=GameReadout.HudHeight;
                last=sample;view.Update(sample);
            }
            if(IsVisible && Left==bounds.Left && Top==bounds.Top && Width==bounds.Width && Height==bounds.Height) return;
            Width=bounds.Width;Height=bounds.Height;
            Left=bounds.Left;Top=bounds.Top;
            if(!IsVisible) {
                fade.Reset();
                Show();
                fade.Transition(true);
            }
        }
    }

    internal static partial class Windows
    {
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Bounds rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref System.Drawing.Point p);
        internal static void MakeHudClickThrough(Window w)
        {
            ToolWindow(w,false);
            var handle=new WindowInteropHelper(w).Handle;
            SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x20);
        }
        internal static Rect GameBounds(ActiveWindow app,double dpi)
        {
            Bounds rect;
            var origin=new System.Drawing.Point();
            if(app==null || app.Handle!=GetForegroundWindow() || !StillOpen(app) || IsIconic(app.Handle) ||
                !GetClientRect(app.Handle,out rect) || !ClientToScreen(app.Handle,ref origin) ||
                rect.Right<=0 || rect.Bottom<=0) return Rect.Empty;
            return new Rect(origin.X/dpi,origin.Y/dpi,rect.Right/dpi,rect.Bottom/dpi);
        }
    }
}
