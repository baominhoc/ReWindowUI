using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ReWindow
{
    // The shell survives content refreshes (search, calendar, volume, etc.).
    // Animate only the composed surface, never the native window's size or layout.
    internal sealed class PopupWindow : Window
    {
        readonly RevealMotion surface=new RevealMotion(0.93,12,false);
        public string Page {get;private set;}
        public double? TriggerX;
        public GlassSurface Body { get {return (GlassSurface)surface.Child;} }

        public PopupWindow(string page)
        {
            Page=page;
            Title="ReWindow panel";
            AllowsTransparency=true;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            Background=Brushes.Transparent;
            ShowInTaskbar=false;Topmost=true;
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            SourceInitialized+=delegate {Windows.ToolWindow(this,true);};
            Content=surface;
        }

        internal void Prepare(string page)
        {
            Page=page;
            surface.Reset();
        }

        internal void ReleaseBody()
        {
            // Retain the HWND only. Never carry a text box, search, selected
            // item, timer callback or animation completion into another view.
            if(IsVisible) Hide();
            FocusManager.SetFocusedElement(this,null);
            surface.Reset();
            surface.Child=null;
            TriggerX=null;
            Page=null;
        }

        public void SetBody(GlassSurface body,Rect area)
        {
            body.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            Width=Math.Min(area.Width,Math.Ceiling(body.DesiredSize.Width));
            Height=Math.Min(area.Height-76,Math.Ceiling(body.DesiredSize.Height));
            surface.Child=body;
        }

        public void Anchor(double screenX)
        {
            double x=Math.Max(0,Math.Min(1,(screenX-Left)/Width));
            if(Double.IsNaN(x)) x=0.5;
            surface.RenderTransformOrigin=new Point(x,Profile.AtTop?0:1);
        }

        public void Transition(bool open,Action completed=null)
        {
            IsHitTestVisible=open;
            if(Page=="home" && UI.Motion && Width>90 && Height>100) {
                double w=Math.Min(Width-32,IslandWidth);
                double cx=surface.RenderTransformOrigin.X*Width;
                var compact=new Rect(Math.Max(15,Math.Min(Width-w-15,cx-w/2)),
                    Profile.AtTop?14:Height-68,w,54);
                var expanded=new Rect(0,0,Width,Height);
                var cut=surface.Clip as RectangleGeometry;
                Rect from=cut==null?(open?compact:expanded):cut.Rect;
                cut=new RectangleGeometry(from,27,27);
                surface.Clip=cut;
                cut.BeginAnimation(RectangleGeometry.RectProperty,new RectAnimation(from,open?expanded:compact,
                    TimeSpan.FromMilliseconds(open?235:145)) {
                    EasingFunction=new CubicEase {EasingMode=open?EasingMode.EaseOut:EasingMode.EaseIn}
                });
            }
            surface.Transition(open,completed);
        }
        public double IslandWidth=144;
    }

    internal sealed class RevealMotion : Decorator
    {
        readonly ScaleTransform scale=new ScaleTransform();
        readonly TranslateTransform slide=new TranslateTransform();
        readonly double closedScale, distance;
        internal event Action MotionStarted;
        int transition;
        readonly DispatcherTimer deadline=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(750)};
        Action pending;
        double Offset { get {return Profile.AtTop?-distance:distance;} }

        public RevealMotion(double closedScale,double distance,bool open)
        {
            this.closedScale=closedScale;
            this.distance=distance;
            var transform=new TransformGroup();
            transform.Children.Add(scale);
            transform.Children.Add(slide);
            RenderTransform=transform;
            // Fullscreen applications can suspend rendering while the UI
            // dispatcher still runs. Finish even if the animation never ticks.
            deadline.Tick+=delegate {if(pending!=null) pending();};
            Settle(open);
        }

        public void Reset(bool open=false)
        {
            transition++;
            Settle(open);
        }

        void Settle(bool open)
        {
            deadline.Stop();
            pending=null;
            IsHitTestVisible=open;
            Clip=null;
            Opacity=open?1:0;
            scale.ScaleX=scale.ScaleY=open?1:closedScale;
            slide.Y=open?0:Offset;
            BeginAnimation(OpacityProperty,null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
            slide.BeginAnimation(TranslateTransform.YProperty,null);
            CacheMode=null;
        }

        // Start at the current animated values when a click reverses direction.
        // The revision also rejects a completion already queued by the old clock.
        public void Transition(bool open,Action completed=null)
        {
            deadline.Stop();
            int revision=++transition;
            IsHitTestVisible=open;
            Action finish=delegate {
                if(revision!=transition) return;
                transition++;
                Settle(open);
                if(completed!=null) completed();
            };
            if(!UI.Motion || (!open && Opacity==0)) { finish();return; }

            int duration=open?235:145;
            var ease=new PowerEase {Power=open?3.6:2.0,EasingMode=open?EasingMode.EaseOut:EasingMode.EaseIn};
            var zoom=new DoubleAnimation(scale.ScaleX,open?1:closedScale,TimeSpan.FromMilliseconds(duration)) {EasingFunction=ease};
            var move=new DoubleAnimation(slide.Y,open?0:Offset,TimeSpan.FromMilliseconds(duration)) {EasingFunction=ease};
            var fade=new DoubleAnimation(Opacity,open?1:0,TimeSpan.FromMilliseconds(open?155:duration)) {
                EasingFunction=new QuadraticEase {EasingMode=open?EasingMode.EaseOut:EasingMode.EaseInOut}
            };
            // Reuse the rendered layer during motion, then return to sharp vector text.
            if(CacheMode==null) CacheMode=new BitmapCache();
            move.Completed+=delegate {finish();};
            pending=finish;
            deadline.Start();
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,zoom);
            BeginAnimation(OpacityProperty,fade);
            slide.BeginAnimation(TranslateTransform.YProperty,move);
            if(MotionStarted!=null) MotionStarted();
        }
    }
}
