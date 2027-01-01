using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ReWindow
{
    internal sealed class ActiveWindow
    {
        public IntPtr Handle;
        public int Pid;
        public string Game,App;
        public bool Own;
    }

    internal static partial class Windows
    {
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access,bool inherit,int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder path,ref int length);

        // Query only the executable's identity. Never access process memory,
        // input, command lines, or game files.
        static string ProgramPath(int pid)
        {
            const int QueryLimitedInformation=0x1000;
            IntPtr process=OpenProcess(QueryLimitedInformation,false,pid);
            if(process==IntPtr.Zero) return "";
            try {
                int size=1024;
                var path=new StringBuilder(size);
                return QueryFullProcessImageName(process,0,path,ref size)?path.ToString():"";
            } finally { CloseHandle(process); }
        }

        internal static bool StillOpen(ActiveWindow app)
        {
            int pid;
            return app!=null && IsWindowVisible(app.Handle) &&
                GetWindowThreadProcessId(app.Handle,out pid)!=0 && pid==app.Pid;
        }

        internal static ActiveWindow FindT3()
        {
            ActiveWindow found=null;
            EnumWindows(delegate(IntPtr hwnd,IntPtr ignored) {
                int pid;
                if(!IsWindowVisible(hwnd) || ShellOrOwn(hwnd,out pid) || GetWindow(hwnd,4)!=IntPtr.Zero) return true;
                string name=Path.GetFileNameWithoutExtension(ProgramPath(pid));
                if(!AppRecognition.IsT3(name)) return true;
                found=new ActiveWindow {Handle=hwnd,Pid=pid,App="T3 Code"};
                return false;
            },IntPtr.Zero);
            return found;
        }

        internal static ActiveWindow ActiveApp(bool ai,bool games)
        {
            var app=new ActiveWindow {Handle=GetForegroundWindow()};
            int pid;
            if(ShellOrOwn(app.Handle,out pid) || !IsWindowVisible(app.Handle) || IsIconic(app.Handle)) {
                app.Own=pid==Own;
                return app;
            }
            app.Pid=pid;
            var path=ProgramPath(pid);
            var name=Path.GetFileNameWithoutExtension(path);
            if(games && name.Length==0) {
                // Some games expose a process name but no installation path.
                try {using(var process=Process.GetProcessById(pid)) name=process.ProcessName;}
                catch(ArgumentException) {return app;}
                catch(InvalidOperationException) {return app;}
                catch(Win32Exception) {return app;}
            }
            string title="";
            if((games && (name=="javaw" || name=="java")) || (ai && AppRecognition.Browser(name))) {
                var b=new StringBuilder(512);
                GetWindowText(app.Handle,b,b.Capacity);
                title=b.ToString();
            }
            if(ai) app.App=AppRecognition.AiApp(name,title);
            if(games && app.App==null && !AppRecognition.Browser(name))
                app.Game=AppRecognition.Game(name,path,title);
            return app;
        }
    }
}
