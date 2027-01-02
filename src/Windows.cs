using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReWindow
{
    internal sealed class TaskItem : INotifyPropertyChanged
    {
        public IntPtr Handle;
        public int Pid;
        public bool Minimized;
        string title;
        public string Title {
            get {return title;}
            set {
                if(title==value) return;
                title=value;
                var handler=PropertyChanged;
                if(handler!=null) handler(this,new PropertyChangedEventArgs("Title"));
            }
        }
        public ImageSource Icon;
        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal static partial class Windows
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left, Top, Right, Bottom; }
        delegate bool Visit(IntPtr hwnd, IntPtr unused);
        [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit, IntPtr unused);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] static extern IntPtr GetClassLongPtrW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int len);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int len);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string title);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point point);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory m);
        [StructLayout(LayoutKind.Sequential)]
        struct Memory
        {
            public uint Size, Load;
            public ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended;
        }

        static readonly int Own = Process.GetCurrentProcess().Id;
        static readonly Dictionary<IntPtr,TaskItem> Icons = new Dictionary<IntPtr,TaskItem>();
        static readonly Usage barUsage=new Usage();
        public static int Cpu, Ram;
        public static double TotalRam, UsedRam;

        // A folded bar does not tick its meters. Keep a separate sample
        // interval for the in-game overlay.
        internal sealed class Usage
        {
            long lastTotal,lastIdle;
            public void Read(GameSample s)
            {
                long idle,kernel,user;
                if(GetSystemTimes(out idle,out kernel,out user)) {
                    long total=kernel+user, elapsed=total-lastTotal;
                    if(lastTotal>0 && elapsed>0)
                        s.CpuUsage=(int)Math.Max(0,Math.Min(100,Math.Round(100.0*(elapsed-idle+lastIdle)/elapsed)));
                    lastTotal=total; lastIdle=idle;
                }
                var m=new Memory {Size=(uint)Marshal.SizeOf(typeof(Memory))};
                if(GlobalMemoryStatusEx(ref m)) {
                    s.RamUsage=(int)m.Load;
                    s.TotalRam=m.Total/1073741824.0;
                    s.UsedRam=(m.Total-m.Free)/1073741824.0;
                }
            }
        }
        public static void ReadStats()
        {
            var s=new GameSample();
            barUsage.Read(s);
            Cpu=s.CpuUsage??Cpu;Ram=s.RamUsage??Ram;
            TotalRam=s.TotalRam??TotalRam;UsedRam=s.UsedRam??UsedRam;
        }

        // The bar stays out of Alt+Tab and clicking it need not steal keyboard focus.
        public static void ToolWindow(Window w,bool activate)
        {
            var handle = new WindowInteropHelper(w).Handle;
            int style=GetWindowLong(handle,-20);
            SetWindowLong(handle,-20,style|0x80|(activate?0:0x08000000));
            if(!activate) HwndSource.FromHwnd(handle).AddHook(DockMouseActivate);
        }

        // Deliver the click to the dock without moving activation away from
        // the popup before WPF raises Button.Click on release.
        static IntPtr DockMouseActivate(IntPtr h,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            const int WM_MOUSEACTIVATE=0x21, MA_NOACTIVATE=3;
            if(message!=WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled=true;
            return (IntPtr)MA_NOACTIVATE;
        }

        public static void ToggleDesktop()
        {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            try { shell.ToggleDesktop(); }
            finally { Marshal.ReleaseComObject(shell); }
        }

        public static Point Cursor(double dpi)
        {
            System.Drawing.Point p;
            GetCursorPos(out p);
            return new Point(p.X/dpi,p.Y/dpi);
        }

        internal static bool IsReWindow(IntPtr window)
        {
            int pid;
            if(GetWindowThreadProcessId(window,out pid)==0 || pid==Own) return false;
            try {
                using(var app=Process.GetProcessById(pid))
                    return String.Equals(app.ProcessName,"ReWindow",StringComparison.OrdinalIgnoreCase);
            } catch(ArgumentException) {return false;}
              catch(InvalidOperationException) {return false;}
              catch(Win32Exception) {return false;}
        }

        static bool ShellOrOwn(IntPtr hwnd,out int pid)
        {
            GetWindowThreadProcessId(hwnd,out pid);
            if(pid==Own || pid==0) return true;
            var b=new StringBuilder(96);
            GetClassName(hwnd,b,b.Capacity);
            switch(b.ToString()) {
                case "Progman": case "WorkerW": case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd": case "Windows.UI.Core.CoreWindow": return true;
                default: return false;
            }
        }

        public static bool Overlaps(Rect area,double dpi)
        {
            var h=GetForegroundWindow();
            Bounds b;
            int pid;
            if(ShellOrOwn(h,out pid) || IsIconic(h) || !GetWindowRect(h,out b)) return false;
            return b.Right>b.Left && b.Bottom>b.Top &&
                area.IntersectsWith(new Rect(b.Left/dpi,b.Top/dpi,(b.Right-b.Left)/dpi,(b.Bottom-b.Top)/dpi));
        }

        public static List<TaskItem> Tasks()
        {
            var tasks=new List<TaskItem>();
            var live=new HashSet<IntPtr>();
            var b=new StringBuilder(512);
            EnumWindows(delegate(IntPtr h,IntPtr arg) {
                int pid;
                if(!IsWindowVisible(h) || ShellOrOwn(h,out pid)) return true;
                int style=GetWindowLong(h,-20), cloak;
                if((style&0x40000)==0 && ((style&0x80)!=0 || GetWindow(h,4)!=IntPtr.Zero)) return true;
                if(DwmGetWindowAttribute(h,14,out cloak,4)==0 && cloak!=0) return true;
                b.Clear();
                if(GetWindowText(h,b,b.Capacity)==0) return true;
                TaskItem cached;
                if(!Icons.TryGetValue(h,out cached) || cached.Pid!=pid) {
                    Icons[h]=cached=new TaskItem{Handle=h,Pid=pid,Icon=TaskIcon(h)};
                }
                live.Add(h);
                tasks.Add(new TaskItem {Handle=h,Pid=pid,Title=b.ToString(),Icon=cached.Icon,Minimized=IsIconic(h)});
                return true;
            },IntPtr.Zero);
            foreach(var h in Icons.Keys.Where(k=>!live.Contains(k)).ToArray()) Icons.Remove(h);
            return tasks;
        }

        static ImageSource TaskIcon(IntPtr h)
        {
            IntPtr icon;
            SendMessageTimeout(h,0x7F,(IntPtr)1,IntPtr.Zero,2,32,out icon);
            if(icon==IntPtr.Zero) icon=GetClassLongPtrW(h,-14);
            if(icon==IntPtr.Zero) icon=GetClassLongPtrW(h,-34);
            if(icon==IntPtr.Zero) return null;
            try {
                // The application owns this HICON. Copy its pixels, never destroy it.
                var source=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            } catch (Exception) { return null; }
        }

        static bool SameWindow(TaskItem task)
        {
            int pid;
            return task!=null && task.Handle!=IntPtr.Zero && IsWindowVisible(task.Handle) &&
                GetWindowThreadProcessId(task.Handle,out pid)!=0 && pid==task.Pid;
        }

        // Re-check the live window at click time. WM_CLOSE leaves the normal
        // save, confirmation and cancellation decisions with the application.
        internal static bool RequestCloseMinimized(TaskItem task)
        {
            const uint WM_CLOSE=0x0010;
            return SameWindow(task) && task.Minimized && IsIconic(task.Handle) && IsWindowEnabled(task.Handle) &&
                PostMessage(task.Handle,WM_CLOSE,IntPtr.Zero,IntPtr.Zero);
        }

        public static void Switch(TaskItem task,bool toggle)
        {
            if(!SameWindow(task)) return;
            if(toggle && GetForegroundWindow()==task.Handle) { ShowWindowAsync(task.Handle,6); return; }
            if(IsIconic(task.Handle)) ShowWindowAsync(task.Handle,9);
            SetForegroundWindow(task.Handle);
        }

        // Look up the shell every time. Explorer can recreate a tray window or
        // restart with a new process ID, including during sign-in.
        internal static IEnumerable<IntPtr> Taskbars()
        {
            int shellPid;
            if(GetWindowThreadProcessId(GetShellWindow(),out shellPid)==0) yield break;
            foreach(string name in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"}) {
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(IntPtr.Zero,h,name,null))!=IntPtr.Zero) {
                    int pid;
                    if(GetWindowThreadProcessId(h,out pid)!=0 && pid==shellPid) yield return h;
                }
            }
        }
        internal static bool TaskbarVisible(IntPtr handle) { return IsWindowVisible(handle); }
        internal static bool SetTaskbarVisible(IntPtr handle,bool visible)
        {
            const int Hide=0, ShowWithoutActivation=8;
            return ShowWindowAsync(handle,visible?ShowWithoutActivation:Hide);
        }
    }
}
