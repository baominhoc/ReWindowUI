using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Accessibility;

namespace ReWindow
{
    // GoTiengViet's tray button describes the *next* action. Query it even
    // when Explorer's taskbar is hidden. No key hooks or simulated keystrokes.
    internal sealed class VietnameseTray
    {
        const uint Client=0xFFFFFFFC;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window,ref System.Drawing.Point point);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
        [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window,uint id,
            ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IAccessible buttons);

        IntPtr lastToolbar;
        int lastIndex;

        static bool IsCaption(string text,string caption)
        {
            return text.Equals(caption,StringComparison.OrdinalIgnoreCase) ||
                (text.StartsWith(caption+" (",StringComparison.OrdinalIgnoreCase) && text.EndsWith(")",StringComparison.Ordinal));
        }

        public static string Mode(string text)
        {
            if(String.IsNullOrWhiteSpace(text)) return null;
            text=text.Trim();
            if(IsCaption(text,"Bấm để dừng Gõ Tiếng Việt")) return "V";
            if(IsCaption(text,"Bấm để bật Gõ Tiếng Việt")) return "E";
            return null;
        }

        // Explorer can move the real pointer to the icon when asked to run its
        // accessibility default action. Instead address only the tray toolbar.
        static bool ToggleButton(IAccessible buttons,IntPtr toolbar,int index,string expected)
        {
            int x,y,width,height;
            buttons.accLocation(out x,out y,out width,out height,index);
            if(width<=0 || height<=0) return false;
            var point=new System.Drawing.Point(x+width/2,y+height/2);
            object hit=buttons.accHitTest(point.X,point.Y);
            if(!(hit is int) || (int)hit!=index || buttons.get_accName(index)!=expected) return false;
            if(!ScreenToClient(toolbar,ref point) || point.X<0 || point.Y<0 ||
               point.X>short.MaxValue || point.Y>short.MaxValue) return false;
            const uint WM_LBUTTONDOWN=0x0201, WM_LBUTTONUP=0x0202;
            const int MK_LBUTTON=1;
            var position=(IntPtr)((point.Y<<16)|point.X);
            // The notification toolbar requires both halves of a click.
            // These are client coordinates in that toolbar, not desktop input.
            return PostMessage(toolbar,WM_LBUTTONDOWN,(IntPtr)MK_LBUTTON,position) &&
                   PostMessage(toolbar,WM_LBUTTONUP,IntPtr.Zero,position);
        }

        string Check(IntPtr toolbar,int pid,bool press,bool cached)
        {
            int owner;
            if(toolbar==IntPtr.Zero || GetWindowThreadProcessId(toolbar,out owner)==0 || owner!=pid) return null;
            var iid=typeof(IAccessible).GUID;
            IAccessible buttons;
            if(AccessibleObjectFromWindow(toolbar,Client,ref iid,out buttons)!=0 || buttons==null) return null;
            try {
                int count=buttons.accChildCount;
                for(int i=cached?lastIndex:1;i<=count;i++) {
                    string text;
                    try {text=buttons.get_accName(i);}
                    catch(COMException) {if(cached) break;continue;}
                    if(Mode(text)==null) {if(cached) break;continue;}
                    // Explorer can reorder its buttons. Never act on an index
                    // saved during a previous poll without rechecking its label.
                    if(press && !ToggleButton(buttons,toolbar,i,text)) return null;
                    lastToolbar=toolbar;
                    lastIndex=i;
                    return text;
                }
            } finally {Marshal.ReleaseComObject(buttons);}
            return null;
        }

        string Scan(IntPtr parent,int pid,bool press)
        {
            if(parent==IntPtr.Zero) return null;
            IntPtr toolbar=IntPtr.Zero;
            while((toolbar=FindWindowEx(parent,toolbar,"ToolbarWindow32",null))!=IntPtr.Zero) {
                string found=Check(toolbar,pid,press,false);
                if(found!=null) return found;
            }
            return null;
        }

        public string Read(bool press)
        {
            int pid;
            if(GetWindowThreadProcessId(GetShellWindow(),out pid)==0) return null;
            if(lastToolbar!=IntPtr.Zero) {
                string found=Check(lastToolbar,pid,press,true);
                if(found!=null) return found;
                lastToolbar=IntPtr.Zero;
            }
            IntPtr taskbar=FindWindow("Shell_TrayWnd",null);
            IntPtr tray=taskbar==IntPtr.Zero?IntPtr.Zero:FindWindowEx(taskbar,IntPtr.Zero,"TrayNotifyWnd",null);
            IntPtr pager=tray==IntPtr.Zero?IntPtr.Zero:FindWindowEx(tray,IntPtr.Zero,"SysPager",null);
            return Scan(pager,pid,press)??Scan(tray,pid,press)??Scan(FindWindow("NotifyIconOverflowWindow",null),pid,press);
        }
    }

    internal sealed partial class Dock
    {
        Func<bool,string> readTyping=new VietnameseTray().Read;
        string typingHint;
        bool checkingTyping,queuedSwitch,builtTyping;
        Button typingButton;
        Border typingBadge;
        TextBlock typingLabel;
        int typingMisses;

        void PollTyping(bool toggle=false)
        {
            if(quitting) return;
            if(checkingTyping) {
                if(toggle) queuedSwitch=!queuedSwitch;
                return;
            }
            checkingTyping=true;
            // Serialize accessibility calls off the UI thread. The tray action
            // is asynchronous, so wait for the actual new caption to arrive.
            Task.Run(async delegate {
                string result=null;
                try {
                    result=readTyping(toggle);
                    if(toggle && result!=null) {
                        string before=result;
                        for(int i=0;i<4 && (result==before || result==null);i++) {
                            await Task.Delay(55).ConfigureAwait(false);
                            result=readTyping(false);
                        }
                    }
                } catch(COMException) {result=null;}
                  catch(ArgumentException) {result=null;}
                  catch(InvalidComObjectException) {result=null;}
                PostTyping(result);
            });
        }

        void PostTyping(string result)
        {
            if(Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                checkingTyping=false;
                if(quitting) return;
                UpdateTyping(result);
                if(queuedSwitch) {queuedSwitch=false;PollTyping(true);}
            }),DispatcherPriority.Background);
        }

        void UpdateTyping(string hint)
        {
            if(VietnameseTray.Mode(hint)==null) {
                if(typingHint!=null && ++typingMisses<2) return;
                hint=null;
            } else typingMisses=0;
            bool changed=typingHint!=hint;
            if(changed && typingHint!=null && hint!=null) {
                activity.Keyboard(VietnameseTray.Mode(hint));
                PresentIsland(DateTime.Now,true);
            }
            typingHint=hint;
            if(builtTyping!=(hint!=null)) {
                if(!islands.IsMouseCaptureWithin) BuildBar();
            } else if(changed && hint!=null) PaintTyping();
        }

        void PaintTyping()
        {
            string mode=VietnameseTray.Mode(typingHint);
            bool vi=mode=="V";
            typingLabel.Text=mode;
            typingLabel.Foreground=UI.Brush(vi?"#241036":UI.Ink);
            typingBadge.Background=UI.Brush(vi?UI.Lilac:"#52201939");
            string label="GoTiengViet · "+(vi?"Tiếng Việt":"English")+"\n"+typingHint;
            typingButton.ToolTip=label;
            AutomationProperties.SetName(typingButton,label);
        }

        Button TypingButton(double width)
        {
            typingLabel=UI.Text("",14,"#241036",true);
            typingLabel.TextAlignment=TextAlignment.Center;
            typingBadge=UI.Box(typingLabel,UI.Clear,8);
            typingBadge.Width=typingBadge.Height=25;
            typingBadge.HorizontalAlignment=HorizontalAlignment.Center;
            typingBadge.VerticalAlignment=VerticalAlignment.Center;
            typingBadge.BorderBrush=UI.Brush("#6AFFFFFF");
            typingBadge.BorderThickness=new Thickness(1);
            typingButton=UI.Button(typingBadge,"GoTiengViet",delegate {
                Dismiss();
                PollTyping(true);
            },width,42,UI.Clear,17,true);
            PaintTyping();
            return typingButton;
        }
    }
}
