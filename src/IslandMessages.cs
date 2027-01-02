using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ReWindow
{
    // A local, text-only status channel. No commands, paths or links are
    // executed. The receiving window only dispatches known activity types.
    internal static class IslandMessages
    {
        const int CopyData=0x004A,Tag=0x52574931,MaxChars=360;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern int RegisterWindowMessage(string name);
        internal static readonly int DiscordQuery=RegisterWindowMessage("ReWindow.DiscordPresence.State.v1");
        internal static readonly int HudQuery=RegisterWindowMessage("ReWindow.GameHud.State.v1");
        internal static readonly int BarQuery=RegisterWindowMessage("ReWindow.Bar.State.v1");
        [StructLayout(LayoutKind.Sequential)]
        struct Packet {public IntPtr Type;public int Bytes;public IntPtr Text;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr dest,int message,IntPtr w,ref Packet data,uint flags,uint timeout,out IntPtr result);

        public static int Send(string[] args)
        {
            var text=String.Join(" ",args.Skip(1));
            if(IslandSignal.Parse(text)==null) return 2;
            var target=IntPtr.Zero;
            while((target=FindWindowEx(IntPtr.Zero,target,null,"ReWindow"))!=IntPtr.Zero) {
                if(Windows.IsReWindow(target)) return SendTo(target,text)?0:3;
            }
            return 3;
        }

        internal static bool SendTo(IntPtr target,string text)
        {
            if(target==IntPtr.Zero || IslandSignal.Parse(text)==null) return false;
            var data=new Packet {Type=(IntPtr)Tag,Bytes=text.Length*2,Text=Marshal.StringToHGlobalUni(text)};
            try {
                IntPtr ack;
                return SendMessageTimeout(target,CopyData,IntPtr.Zero,ref data,2,800,out ack)!=IntPtr.Zero && ack==(IntPtr)1;
            } finally { Marshal.FreeHGlobal(data.Text); }
        }

        public static void Listen(Dock dock)
        {
            var source=HwndSource.FromHwnd(new WindowInteropHelper(dock).Handle);
            HwndSourceHook hook=delegate(IntPtr h,int message,IntPtr w,IntPtr l,ref bool handled) {
                if(BarQuery!=0 && message==BarQuery) {handled=true;return (IntPtr)dock.BarStatusFlags;}
                if(HudQuery!=0 && message==HudQuery) {handled=true;return (IntPtr)dock.HudStatus;}
                // Return only an enum to the local status check, never the ID or account.
                if(DiscordQuery!=0 && message==DiscordQuery) {
                    handled=true;
                    return (IntPtr)(1+(int)dock.DiscordState);
                }
                if(message!=CopyData || l==IntPtr.Zero) return IntPtr.Zero;
                var data=(Packet)Marshal.PtrToStructure(l,typeof(Packet));
                if(data.Type!=(IntPtr)Tag || data.Text==IntPtr.Zero || data.Bytes<2 ||
                   data.Bytes>2*MaxChars || (data.Bytes%2)!=0) return IntPtr.Zero;
                var signal=IslandSignal.Parse(Marshal.PtrToStringUni(data.Text,data.Bytes/2));
                if(signal==null) return IntPtr.Zero;
                handled=true;
                dock.Dispatcher.BeginInvoke(new Action(()=>dock.ReceiveActivity(signal)),DispatcherPriority.Normal);
                return (IntPtr)1;
            };
            source.AddHook(hook);
            // HwndSource keeps hooks weakly. Retain this one until the dock closes.
            dock.Closed+=delegate {if(!source.IsDisposed) source.RemoveHook(hook);};
        }
    }
}
