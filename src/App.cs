using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ReWindow
{
    internal static class Entry
    {
        // One instance per interactive Windows session. Relaunching reveals a hidden bar.
        [STAThread]
        public static int Main(string[] args)
        {
            try {
                if(args.Length!=0 && args[0]=="--island") return IslandMessages.Send(args);
                if(Array.IndexOf(args,"--enable-startup")>=0) {Profile.SetStartup(true);return 0;}
                if(Array.IndexOf(args,"--disable-startup")>=0) {Profile.SetStartup(false);return 0;}
                bool first;
                using(var guard=new Mutex(true,@"Local\ReWindowUI.Dock",out first))
                using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ReWindowUI.Show"))
                using(var restore=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ReWindowUI.RestoreTaskbar"))
                using(var stop=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ReWindowUI.Quit")) {
                    if(Array.IndexOf(args,"--restore-taskbar")>=0) {
                        if(first) {
                            Taskbar.RestoreAll();
                            Profile.Read();
                            if(Profile.HideTaskbar) { Profile.HideTaskbar=false;Profile.Save(); }
                        } else restore.Set();
                        return 0;
                    }
                    if(Array.IndexOf(args,"--quit")>=0) { if(!first) stop.Set(); return 0; }
                    if(!first) {show.Set(); return 0;}
                    var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
                    UI.LoadStyles(app);
                    UI.ReadTransparencySetting();
                    Profile.Read();
                    var dock=new Dock();
                    app.MainWindow=dock;
                    var actions=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(450)};
                    actions.Tick+=delegate {
                        if(stop.WaitOne(0)) { dock.Close();return; }
                        if(restore.WaitOne(0)) {
                            dock.SetTaskbarHidden(false);
                            Taskbar.RestoreAll();
                        }
                        else if(show.WaitOne(0)) dock.RecoverBar();
                        dock.SyncTaskbar();
                    };
                    actions.Start();
                    try { app.Run(dock); }
                    finally { actions.Stop();dock.RestoreTaskbar(); }
                }
                return 0;
            } catch(Exception e) {
                // A bad display driver or failed shortcut must never strand Explorer.
                try {
                    Directory.CreateDirectory(Profile.Folder);
                    File.WriteAllText(Path.Combine(Profile.Folder,"last-error.txt"),DateTime.Now+"\r\n"+e);
                } catch { }
                return 1;
            }
        }
    }
}
