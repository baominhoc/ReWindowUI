using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        [StructLayout(LayoutKind.Sequential)]
        struct ScreenBounds {public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll",EntryPoint="GetWindowRect")]
        static extern bool BarRect(IntPtr handle,out ScreenBounds rect);
        [DllImport("user32.dll",EntryPoint="IsIconic")]
        static extern bool BarMinimized(IntPtr handle);
        static int BarStatus()
        {
            IntPtr h=IntPtr.Zero;
            while((h=FindWindowEx(IntPtr.Zero,h,null,"ReWindow"))!=IntPtr.Zero) {
                if(!Windows.IsReWindow(h)) continue;
                ScreenBounds r;
                if(!BarRect(h,out r)) return 2;
                int width=r.Right-r.Left,height=r.Bottom-r.Top;
                var center=new System.Drawing.Point(r.Left+width/2,r.Top+height/2);
                int flags=GetWindowLong(h,-20);
                Console.WriteLine("Bar {0}x{1} at {2},{3} visible={4} minimized={5} topmost={6} center exposed={7}",
                    width,height,r.Left,r.Top,IsWindowVisible(h),BarMinimized(h),(flags&8)!=0,WindowFromPoint(center)==h);
                Console.WriteLine("Primary work area {0}, foreground topmost={1}",SystemParameters.WorkArea,
                    (GetWindowLong(Windows.GetForegroundWindow(),-20)&8)!=0);
                IntPtr value;
                if(QueryPresence(h,IslandMessages.BarQuery,IntPtr.Zero,IntPtr.Zero,2,800,out value)!=IntPtr.Zero &&
                   value!=IntPtr.Zero) {
                    int state=value.ToInt32();
                    Console.WriteLine("Shortcut={0} folded={1} folding={2} peek={3} expanded={4}",
                        (state&2)!=0,(state&4)!=0,(state&8)!=0,(state&16)!=0,(state&32)!=0);
                }
                return 0;
            }
            Console.WriteLine("No live bar window");
            return 1;
        }

        static void CancelMotionClock(RevealMotion motion)
        {
            // Simulate losing the rendering completion at a display switch.
            var group=(TransformGroup)motion.RenderTransform;
            ((TranslateTransform)group.Children[1]).BeginAnimation(TranslateTransform.YProperty,null);
        }
        static void RecoveryChecks()
        {
            var profile=Profile.Serialize();
            bool motion=UI.Motion;
            Profile.Parse(new[]{"top"});
            UI.Motion=false;
            var dock=new Dock(delegate {},new FakePlayback {Ready=true,Level=42},delegate {});
            try {
                dock.area=new Rect(-15000,-15000,1920,1080);
                dock.Left=dock.area.Left;dock.Top=dock.area.Top;
                dock.Loaded+=delegate {dock.edge.Stop();dock.health.Stop();dock.tick.Stop();};
                dock.Show();
                WaitForAnimation(()=>dock.rendered);
                var hwnd=dock.barHandle=new WindowInteropHelper(dock).Handle;
                var before=Windows.GetForegroundWindow();
                Action<string> shown=label=>{
                    dock.UpdateLayout();
                    Require(!dock.folded && !dock.folding && dock.peek==null &&
                        dock.Content==dock.barSurface && dock.barSurface.Child==dock.islands &&
                        dock.barSurface.Opacity==1 && dock.barSurface.IsHitTestVisible && dock.islands.IsVisible &&
                        dock.barSurface.CacheMode==null && dock.Height==BarHeight+2*MarginToEdge &&
                        dock.Width>200 && dock.Width<=dock.area.Width && !BarMinimized(hwnd) && IsWindowVisible(hwnd),
                        "Failed to recover "+label);
                };
                foreach(bool top in new[]{true,false}) {
                    Profile.AtTop=top;
                    dock.Place();
                    double x=dock.area.Left+dock.area.Width/2,y=top?dock.area.Top+3:dock.area.Bottom-3;
                    Point away=new Point(x,dock.area.Top+150);
                    Require(NearEdge(dock.area,new Point(x+180,y),top) && !NearEdge(dock.area,new Point(x+300,y),top) &&
                        !NearEdge(dock.area,away,top),"Wrong edge hot zone");
                    dock.Fold();
                    Require(!dock.CheckReveal(away,true) && dock.folded,"Interrupted fullscreen");
                    Require(dock.CheckReveal(away,false),"No reveal on leaving fullscreen");
                    shown("Alt+Tab to maximized app");
                    Require(!dock.CheckReveal(away,false),"Refreshed grace period repeatedly");
                    dock.Fold();
                    dock.FlashIsland();
                    Require(dock.peek!=null && dock.CheckReveal(new Point(x+180,y),true),"Edge ignored during peek");
                    shown("edge during notification");
                    Require(!dock.CheckReveal(new Point(x+180,y),true),"Repeated raise while hovering");
                    dock.CheckReveal(away,false);
                    dock.Fold();
                    Profile.AutoHide=false;
                    Require(dock.CheckReveal(away,false),"Disabled auto-hide trapped folded bar");
                    shown("auto-hide disabled");
                    Profile.AutoHide=true;
                }
                Console.WriteLine("Top/bottom edge, notification, fullscreen exit and auto-hide recovery passed");
                dock.Fold();
                dock.SetWorkArea(new Rect(-15000,-15000,720,480));
                shown("resolution change while folded");
                dock.barSurface.Reset();
                dock.CheckHost();
                shown("invisible surface");
                dock.Left=-20000;
                dock.CheckHost();
                shown("offscreen host");
                Require(!Windows.HostMissing(hwnd,dock.area,dock.dpi),"Recovery did not reposition the bar");
                dock.Hide();
                dock.CheckHost();
                shown("hidden host");
                dock.WindowState=WindowState.Minimized;
                dock.CheckHost();
                shown("minimized host");
                dock.Topmost=false;
                dock.CheckHost();
                Require(Windows.IsTopmost(hwnd),"Lost native topmost state");
                dock.Fold();
                dock.RecoverBar();
                shown("relaunch");
                Require(before==Windows.GetForegroundWindow(),"Bar recovery stole focus");
                Console.WriteLine("Native hidden, minimized, demoted, displaced and invisible dock recovery passed");

                UI.Motion=true;
                dock.Fold();
                dock.SetWorkArea(new Rect(-15000,-15000,1280,720));
                shown("display change mid-fold");
                dock.Fold();
                CancelMotionClock(dock.barSurface);
                WaitForAnimation(()=>dock.folded);
                dock.Reveal();
                CancelMotionClock(dock.barSurface);
                WaitForAnimation(()=>dock.barSurface.CacheMode==null);
                shown("lost animation completion");
                for(int n=0;n<20;n++) {
                    dock.Fold();
                    dock.RecoverBar();
                }
                var time=System.Diagnostics.Stopwatch.StartNew();
                WaitForAnimation(()=>time.ElapsedMilliseconds>850);
                shown("late fold callbacks");
                Console.WriteLine("Interrupted render, display changes and 20 rapid recovery cycles passed");
            } finally {dock.Close();Profile.Parse(profile);UI.Motion=motion;}
        }
    }
}
