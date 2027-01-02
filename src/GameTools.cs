using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ReWindow
{
    // Only run the installed utilities from their standard installation folders.
    // Windows handles their normal UAC prompts. Never apply a hardware profile.
    internal static class GameTools
    {
        static readonly string Programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        internal static readonly string Afterburner=Path.Combine(Programs,"MSI Afterburner","MSIAfterburner.exe");
        internal static readonly string Rtss=Path.Combine(Programs,"RivaTuner Statistics Server","RTSS.exe");
        internal static bool Available {get {return Programs.Length>0 && (File.Exists(Afterburner) || File.Exists(Rtss));}}

        static bool Running(string path)
        {
            var matches=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
            try {
                using(var me=Process.GetCurrentProcess()) {
                    foreach(var p in matches) {
                        try {if(p.SessionId==me.SessionId) return true;}
                        catch(InvalidOperationException) {}
                    }
                }
                return false;
            } finally {foreach(var p in matches) p.Dispose();}
        }
        static void Launch(string path,string arguments)
        {
            using(Process.Start(new ProcessStartInfo(path,arguments) {
                UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path),WindowStyle=ProcessWindowStyle.Minimized
            })) {}
        }

        internal static string Start(Func<bool> cancelled)
        {
            try {
                if(!Available) return "Install MSI Afterburner and RTSS to enable both sensors.";
                if(File.Exists(Afterburner) && !Running(Afterburner) && !cancelled()) {
                    Launch(Afterburner,"-m");
                    // Afterburner normally starts RTSS when framerate is enabled.
                    for(int i=0;i<8 && !cancelled();i++) {
                        Thread.Sleep(500);
                        if(Running(Rtss)) return null;
                    }
                }
                if(File.Exists(Rtss) && !Running(Rtss) && !cancelled()) Launch(Rtss,"");
                return null;
            } catch(Win32Exception e) {
                return e.NativeErrorCode==1223?"Launch cancelled. Use Start tools to retry.":"Windows could not open the monitoring tools.";
            } catch(Exception) {return "Monitoring tools unavailable.";}
        }
    }

    internal sealed partial class Dock
    {
        // Remember the attempt across Alt+Tab and UAC switches. Never
        // retry a declined prompt on a timer or start tools for a script.
        int attemptedGame;
        string toolsMessage;
        volatile bool startingTools;
        CancellationTokenSource toolRequest;
        void StopToolRequest()
        {
            if(toolRequest!=null) toolRequest.Cancel();
        }
        async void StartTools()
        {
            if(!monitorDesktop || quitting || startingTools) return;
            startingTools=true;toolsMessage=null;
            var pending=toolRequest=new CancellationTokenSource();
            try {
                string message=await Task.Run(()=>GameTools.Start(()=>pending.IsCancellationRequested));
                if(!pending.IsCancellationRequested) toolsMessage=message;
            } finally {
                startingTools=false;
                toolRequest=null;
                pending.Dispose();
            }
            if(!quitting && page=="system" && refreshPage!=null) refreshPage();
        }

        internal bool ShouldStartTools(IslandSignal game,bool foreground)
        {
            if(game==null || game.Finished) {attemptedGame=0;return false;}
            if(!foreground || game.State!="start" || game.Target==null || game.SourceId<=0 ||
               game.SourceId!=game.Target.Pid || !Profile.GameHud || !Profile.DetectGames ||
               !Profile.AutoGameTools || startingTools || attemptedGame==game.Target.Pid) return false;
            attemptedGame=game.Target.Pid;
            return true;
        }
    }
}
