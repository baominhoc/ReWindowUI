using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        static Rect InView(FrameworkElement child,FrameworkElement root)
        {
            return child.TransformToAncestor(root).TransformBounds(new Rect(child.RenderSize));
        }

        static IEnumerable<FrameworkElement> ControlsIn(FrameworkElement root)
        {
            return Visuals<FrameworkElement>(root).Where(c=>c is Button || c is Slider || c is TextBox);
        }

        void AssertDockSize(string test)
        {
            var sz=Layout(islands);
            Require(sz.Width<=Width+1 && Width<=area.Width && Left>=area.Left-1 && Left+Width<=area.Right+1 &&
                    Top>=area.Top-1 && Top+Height<=area.Bottom+1,"Bar escaped work area: "+test);
            // TransformToAncestor returns local coordinates before the root's
            // layout transform. The outer size above already includes it.
            var scale=islands.LayoutTransform.Value.M11;
            sz=islands.RenderSize;
            var previous=Rect.Empty;
            foreach(GlassSurface pane in islands.Children) {
                var rect=InView(pane,islands);
                Require(rect.Height>=40 && rect.Left>=-1 && rect.Right<=sz.Width+1,"Offscreen "+pane.Tag+" "+test);
                if(!previous.IsEmpty) Require(rect.Left-previous.Right>=4,"Glass panes overlap "+test);
                previous=rect;
            }
            foreach(var c in ControlsIn(islands)) {
                var r=InView(c,islands);
                Require(r.Width*scale>=27 && r.Height*scale>=30 && r.X>=-1 && r.Right<=sz.Width+1 &&
                        r.Top>=-1 && r.Bottom<=sz.Height+1,"Dock button clipped: "+AutomationProperties.GetName(c)+" "+test);
            }
            Require(islands.Children.OfType<GlassSurface>().Any(b=>(string)b.Tag=="desktop") &&
                    islands.Children.OfType<GlassSurface>().Any(b=>(string)b.Tag=="quick"),"Required action missing "+test);
            Require(taskButtons.Count<=6 && taskButtons.Count<=tasks.Count,"Invalid window slot count "+test);
            Require(minimizedButton!=null && islands.IsAncestorOf(minimizedButton) &&
                minimizedCount.Text==tasks.Count(t=>t.Minimized).ToString(),"Minimized counter missing or stale "+test);
        }

        static bool ScrollsVertically(FrameworkElement element,FrameworkElement root)
        {
            for(DependencyObject parent=element;parent!=null && parent!=root;parent=VisualTreeHelper.GetParent(parent)) {
                var scroll=parent as ScrollViewer;
                if(scroll!=null && scroll.ScrollableHeight>0) return true;
            }
            return false;
        }

        void CheckPanelSize(string kind,string test)
        {
            ShowPage(kind);
            var panel=flyout.Body;
            var measured=Layout(panel);
            string context=kind+" "+test;
            Require(measured.Width<=flyout.Width+1 && measured.Height<=flyout.Height+1 &&
                flyout.Left>=area.Left-1 && flyout.Left+flyout.Width<=area.Right+1 &&
                flyout.Top>=area.Top-1 && flyout.Top+flyout.Height<=area.Bottom+1,
                "Panel spilled off-screen: "+context);
            Require(Profile.AtTop?flyout.Top+panel.Margin.Top>=Top+Height-MarginToEdge:
                flyout.Top+flyout.Height-panel.Margin.Bottom<=Top+MarginToEdge,"Panel overlaps bar: "+context);
            foreach(var c in ControlsIn(panel)) {
                var r=InView(c,panel);
                string label=context+" "+AutomationProperties.GetName(c);
                Require(r.Width>=23 && r.Height>=17,"Undersized control "+label+" size="+r);
                Require(r.Left>=-0.5 && r.Right<=panel.ActualWidth+0.5,"Horizontal clip "+label+" "+r);
                if(!ScrollsVertically(c,panel)) Require(r.Top>=-1 && r.Bottom<=panel.ActualHeight+1,
                    "Vertical clip "+label+" "+r);
                if(c is Slider) Require(r.Width>=70,"Slider lost travel "+label);
                if(c is TextBox) Require(r.Width>=90,"Text field clipped "+label);
            }
            foreach(var list in Visuals<ListBox>(panel))
                Require(list.ActualHeight>=40,"No result row fits "+context);
            foreach(var scroll in Visuals<ScrollViewer>(panel)) {
                if(scroll.ScrollableHeight>1) Require(scroll.ViewportHeight>=40,"Scroll viewport too small "+context);
                Require(scroll.ScrollableWidth<1,"Unexpected horizontal scroll "+context);
            }
            var close=Visuals<Button>(panel).Single(b=>AutomationProperties.GetName(b)=="Close");
            Require(InView(close,panel).Bottom<=panel.ActualHeight,"Close button clipped "+context);
            if(kind=="quick") {
                Require(Visuals<Slider>(panel).Count()==(UI.Transparency?3:1),"Quick settings missing sliders");
                Require(Named<Button>(panel,"Exit ReWindow").IsEnabled,"Exit disabled");
            }
            Dismiss();
        }

        static void ValidateScale(FrameworkElement view,DpiScale dpi)
        {
            view.UseLayoutRounding=true;
            view.SnapsToDevicePixels=true;
            VisualTreeHelper.SetRootDpi(view,dpi);
            var size=Layout(view);
            Require(size.Width>0 && size.Height>0,"No measured size "+view.GetType().Name+" @ "+dpi.DpiScaleX+
                " measured="+size+" actual="+view.RenderSize+" visibility="+view.Visibility);
            var target=new RenderTargetBitmap((int)Math.Ceiling(size.Width*dpi.DpiScaleX),
                (int)Math.Ceiling(size.Height*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
            target.Render(view);
            Require(Math.Abs(VisualTreeHelper.GetDpi(view).DpiScaleX-dpi.DpiScaleX)<0.001,"WPF did not apply test DPI");
        }

        static void DpiChecks()
        {
            var state=Profile.Serialize();
            Profile.Parse(new string[0]);
            var dock=new Dock(delegate {},new FakePlayback {Ready=true,Level=99},delegate {});
            dock.barSurface.Child=null;
            var canvas=new Border {Child=dock.islands,UseLayoutRounding=true};
            int screens=0;
            try {
                foreach(var pixels in new[]{new Size(1280,720),new Size(1366,768),new Size(1920,1080),
                    new Size(1080,1920),new Size(2560,1440),new Size(3840,2160)}) {
                    foreach(var scale in new[]{1.0,1.25,1.5,1.75,2.0,2.5,3.0}) {
                        var dpi=new DpiScale(scale,scale);
                        dock.dpi=scale;
                        dock.typingHint=VietnameseOn;
                        dock.area=new Rect(0,0,pixels.Width/scale,pixels.Height/scale);
                        dock.PopulateFixture(8,105);
                        dock.islands.UseLayoutRounding=true;
                        VisualTreeHelper.SetRootDpi(canvas,dpi);
                        dock.BuildBar();
                        string label=pixels+" @ "+scale;
                        ValidateScale(canvas,dpi);
                        dock.AssertDockSize(label);
                        foreach(string kind in new[]{"apps","tasks","minimized","home","system","quick","discord"}) {
                            var panel=dock.PageContent(kind);
                            ValidateScale(panel,dpi);
                            Require(panel.DesiredSize.Width<=dock.area.Width+1 &&
                                panel.DesiredSize.Height<=dock.area.Height-75,"Scaled pane clipped: "+kind+" "+label);
                            foreach(var c in ControlsIn(panel)) {
                                var bounds=InView(c,panel);
                                Require(bounds.Left>=-1 && bounds.Right<=panel.ActualWidth+1 &&
                                        bounds.Width>=22 && bounds.Height>=16,"DPI control clipped: "+
                                    AutomationProperties.GetName(c)+" "+kind+" "+label+" "+bounds);
                            }
                        }
                        screens++;
                        Drain();
                    }
                }
                Console.WriteLine("WPF rasterization: {0} resolution / DPI pairs, 100-300%, landscape and portrait passed",screens);
            } finally {dock.Close();Profile.Parse(state);}
        }

        static void GeometryChecks(bool full)
        {
            var state=Profile.Serialize();
            bool motion=UI.Motion;
            UI.Motion=false;
            Profile.Parse(new string[0]);
            var dock=new Dock(delegate {},new FakePlayback {Ready=true, Level=100},delegate {});
            var widths=full?new[]{280,300,320,344,345,360,375,414,430,447,448,480,511,512,516,560,600,640,
                711,720,768,800,850,881,882,883,900,960,1024,1100,1199,1280,1366,1536,1920,2560,3840}:
                new[]{320,375,448,640,882,1024,1920};
            int bars=0,panels=0;
            try {
                foreach(int width in widths) {
                    foreach(int pinCount in (full?new[]{0,1,4,8}:new[]{0,8})) {
                        foreach(int windowCount in (full?new[]{0,1,5,6,7,120}:new[]{1,7})) {
                            dock.PopulateFixture(pinCount,windowCount);
                            dock.typingHint=windowCount%2==1?VietnameseOn:null;
                            Profile.AtTop=bars%2==0;
                            dock.area=new Rect(-3000,30,width,530);
                            dock.BuildBar();
                            dock.Place();
                            dock.AssertDockSize(width+"px, pins="+pinCount+", windows="+windowCount);
                            bars++;
                        }
                    }
                    foreach(int height in (full?new[]{240,288,320,360,440,530,600,720,1080}:new[]{360,640})) {
                        dock.PopulateFixture(8,80);
                        Profile.AtTop=(panels/7)%2==0;
                        dock.area=new Rect(15,10,width,height);
                        dock.BuildBar();
                        dock.Place();
                        foreach(string name in new[]{"home","apps","tasks","minimized","system","quick","discord"}) {
                            dock.CheckPanelSize(name,width+"x"+height);
                            panels++;
                        }
                        Drain();
                    }
                }
                Console.WriteLine("Responsive checks: {0} dock layouts, {1} panel layouts passed",bars,panels);
            } finally {
                dock.Close();UI.Motion=motion;Profile.Parse(state);
            }
        }
    }
}
