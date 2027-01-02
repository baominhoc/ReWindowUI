using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReWindow
{
    internal static partial class Windows
    {
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int cmd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SystemParametersInfo(uint action,uint param,out Bounds bounds,uint flags);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd,int id);

        internal static Rect PrimaryWorkArea(double scale)
        {
            Bounds b;
            if(SystemParametersInfo(0x0030,0,out b,0) && b.Right>b.Left && b.Bottom>b.Top)
                return new Rect(b.Left/scale,b.Top/scale,(b.Right-b.Left)/scale,(b.Bottom-b.Top)/scale);
            return SystemParameters.WorkArea;
        }

        internal static bool Fullscreen(IntPtr hwnd,Rect area,double scale)
        {
            int pid;
            Bounds b;
            // Ordinary maximized apps also cover the bar. They shouldn't
            // prevent recovery when Alt+Tab leaves a fullscreen application.
            return !ShellOrOwn(hwnd,out pid) && !IsIconic(hwnd) && !IsZoomed(hwnd) &&
                IsWindowVisible(hwnd) && GetWindowRect(hwnd,out b) &&
                b.Left<=area.Left*scale+1 && b.Right>=area.Right*scale-1 &&
                b.Top<=area.Top*scale+1 && b.Bottom>=area.Bottom*scale-1;
        }

        internal static bool HostMissing(IntPtr hwnd,Rect area,double scale)
        {
            Bounds b;
            if(hwnd==IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd) || !GetWindowRect(hwnd,out b)) return true;
            return b.Right<=b.Left || b.Bottom<=b.Top || b.Right<=area.Left*scale ||
                b.Left>=area.Right*scale || b.Bottom<=area.Top*scale || b.Top>=area.Bottom*scale;
        }

        internal static bool IsTopmost(IntPtr hwnd) {return (GetWindowLong(hwnd,-20)&8)!=0;}

        internal static void RaiseBar(IntPtr hwnd)
        {
            if(hwnd==IntPtr.Zero) return;
            if(IsIconic(hwnd) || !IsWindowVisible(hwnd)) ShowWindow(hwnd,4); // SW_SHOWNOACTIVATE
            const uint noMove=2,noSize=1,noActivate=0x10,noOwnerOrder=0x200;
            SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,noMove|noSize|noActivate|noOwnerOrder);
        }
    }

    internal sealed partial class Dock
    {
        const int RevealKeyId=0x5257;
        bool revealShortcut,wasFullscreen,atRevealEdge,displayChanged;
        IntPtr barHandle;
        internal int BarStatusFlags {
            get {return 1 | (revealShortcut?2:0) | (folded?4:0) | (folding?8:0) |
                (peek!=null?16:0) | (barSurface.Opacity>0.95 && islands.IsVisible?32:0);}
        }

        void InstallRecovery()
        {
            barHandle=new WindowInteropHelper(this).Handle;
            var source=HwndSource.FromHwnd(barHandle);
            // Register a single chord. Do not intercept any other keystrokes.
            const uint noRepeat=0x4000,alt=1,control=2,shift=4;
            revealShortcut=Windows.RegisterHotKey(barHandle,RevealKeyId,noRepeat|alt|control|shift,'R');
            HwndSourceHook hook=delegate(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled) {
                if(message==0x0312 && revealShortcut && w.ToInt32()==RevealKeyId) {
                    handled=true;
                    Dispatcher.BeginInvoke(new Action(RecoverBar),DispatcherPriority.Normal);
                }
                if(message==0x007E || message==0x02E0 || (message==0x0218 && w.ToInt64()==18))
                    displayChanged=true; // display, DPI or resume
                return IntPtr.Zero;
            };
            source.AddHook(hook);
            Closed+=delegate {
                if(revealShortcut) Windows.UnregisterHotKey(barHandle,RevealKeyId);
                if(!source.IsDisposed) source.RemoveHook(hook);
                barHandle=IntPtr.Zero;
            };
        }

        static bool NearEdge(Rect work,Point cursor,bool atTop)
        {
            double half=Math.Min(work.Width/2,Math.Min(240,Math.Max(140,work.Width/8)));
            double depth=atTop?cursor.Y-work.Top:work.Bottom-cursor.Y;
            return depth>=0 && depth<=10 && Math.Abs(cursor.X-(work.Left+work.Width/2))<=half;
        }

        // Use the physical edge, independently of which application gets the
        // mouse messages. The wider target does not intercept desktop clicks.
        bool CheckReveal(Point p,bool fullscreen)
        {
            bool hot=NearEdge(area,p,Profile.AtTop);
            bool entered=hot && !atRevealEdge;
            atRevealEdge=hot;
            bool returned=wasFullscreen && !fullscreen;
            wasFullscreen=fullscreen;
            if(flyout!=null || islands.IsMouseCaptureWithin) return false;
            if(!returned && !entered && (Profile.AutoHide || (!folded && !folding))) return false;
            Reveal(returned);
            return true;
        }

        void CheckHost()
        {
            if(quitting || barHandle==IntPtr.Zero) return;
            if(!IsVisible || WindowState==WindowState.Minimized || Windows.HostMissing(barHandle,area,dpi) ||
                (!folded && !folding && barSurface.CacheMode==null &&
                    (barSurface.Opacity==0 || Content!=barSurface || !barSurface.IsHitTestVisible))) {
                RecoverBar();
                return;
            }
            // Respect the fullscreen game while auto-hidden. Repair the
            // native topmost flag on return or on an explicit reveal.
            if(!folded && !folding && flyout==null && (!wasFullscreen || !Profile.AutoHide) &&
               !Windows.IsTopmost(barHandle)) RaiseDock();
        }

        void RaiseDock()
        {
            if(barHandle==IntPtr.Zero || quitting || flyout!=null) return;
            Windows.RaiseBar(barHandle);
            frost.Request();
        }

        // A second launch and the shortcut must work even if WPF thinks
        // the bar is open but its window or its visual surface isn't visible.
        internal void RecoverBar()
        {
            if(quitting) return;
            if(monitorDesktop) {
                dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
                SetWorkArea(Windows.PrimaryWorkArea(dpi));
            }
            if(!IsVisible && started) Show();
            if(flyout!=null && (!flyout.IsVisible || !flyout.IsActive)) Dismiss();
            if(outgoing!=null) ReleasePopup(outgoing);
            Reveal(true);
        }
    }
}
