using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReWindow
{
    internal sealed class LaunchItem : INotifyPropertyChanged
    {
        public string Title, Id;
        ImageSource icon;
        public bool IconRequested;
        public ImageSource Icon {
            get {return icon;}
            set {
                if(icon==value) return;
                icon=value;
                var changed=PropertyChanged;
                if(changed!=null) changed(this,new PropertyChangedEventArgs("Icon"));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public void Launch()
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\"shell:AppsFolder\\"+Id+"\"") {UseShellExecute=true});
        }
    }

    internal static class Library
    {
        [StructLayout(LayoutKind.Sequential)] struct Size { public int Width, Height; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory {
            [PreserveSig] int GetImage(Size size, uint flags, out IntPtr bitmap);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string name,IntPtr bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory result);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        static ImageSource Extract(string name)
        {
            var iid=typeof(IShellItemImageFactory).GUID;
            IShellItemImageFactory factory;
            if(SHCreateItemFromParsingName(name,IntPtr.Zero,ref iid,out factory)<0) return null;
            IntPtr h=IntPtr.Zero;
            try {
                if(factory.GetImage(new Size{Width=40,Height=40},0x105,out h)<0 || h==IntPtr.Zero) return null;
                var image=Imaging.CreateBitmapSourceFromHBitmap(h,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            } finally {
                if(h!=IntPtr.Zero) DeleteObject(h);
                Marshal.ReleaseComObject(factory);
            }
        }

        internal static ImageSource ReadIcon(string id)
        {
            try { return Extract("shell:AppsFolder\\"+id); }
            catch(COMException) {return null;}
            catch(ArgumentException) {return null;}
            catch(NotSupportedException) {return null;}
        }

        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem {
            void BindToHandler(IntPtr bind,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IEnumShellItems items);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)] out string value);
        }
        [ComImport,Guid("70629033-E363-4A28-A567-0DB78006E6D7"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumShellItems {
            [PreserveSig] int Next(uint n,[MarshalAs(UnmanagedType.Interface)] out IShellItem item,out uint count);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string name,IntPtr bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IShellItem result);

        // Use the parent-relative parsing name (the AppsFolder launch ID).
        // Keep icon resolution separate so slow shell extensions do not block Start.
        public static List<LaunchItem> Read(bool withIcons=true)
        {
            var iid=typeof(IShellItem).GUID;
            const uint relativeName=0x80018001;
            IShellItem folder=null;
            IEnumShellItems items=null;
            var all=new List<LaunchItem>();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try {
                Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName("shell:AppsFolder",IntPtr.Zero,ref iid,out folder));
                var handler=new Guid("94F60519-2850-4924-AA5A-D15E84868039");
                iid=typeof(IEnumShellItems).GUID;
                folder.BindToHandler(IntPtr.Zero,ref handler,ref iid,out items);
                IShellItem item;
                uint count;
                int hr;
                while((hr=items.Next(1,out item,out count))==0 && count==1) {
                    try {
                        string id,title;
                        item.GetDisplayName(relativeName,out id);
                        item.GetDisplayName(0,out title);
                        if(String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(title) ||
                                id.StartsWith(@"\\") || id.IndexOfAny(new[]{'"','\r','\n'})>=0 || !seen.Add(id)) continue;
                        all.Add(new LaunchItem {Title=title,Id=id,Icon=withIcons?ReadIcon(id):null});
                    } catch(COMException) { }
                    finally { Marshal.ReleaseComObject(item); }
                }
                Marshal.ThrowExceptionForHR(hr);
            } finally {
                if(items!=null) Marshal.ReleaseComObject(items);
                if(folder!=null) Marshal.ReleaseComObject(folder);
            }
            return all.OrderBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    internal static class Profile
    {
        public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ReWindowUI");
        public static readonly string Exe=Assembly.GetExecutingAssembly().Location;
        public static readonly string Link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"ReWindow.lnk");
        public static bool AutoHide=true, AtTop=false, HideTaskbar=false;
        public const int MinTint=2, MaxTint=90;
        public static int GlassTint=20;
        public const int MaxSigma=48;
        public static float BlurSigma=16;
        public static bool VioletGlass=true;
        public static bool ShowMedia=true;
        public static bool DetectAi=true, DetectGames=true;
        public static bool GameHud=true,AutoGameTools,UsePresentMon,ShowPing;
        public static int HudCorner=1;
        public static string DiscordId="";
        public static string DiscordName=DiscordPresence.DefaultName;
        public static bool ShareDiscord;
        public static List<string> Pins=new List<string>();
        public static bool SavedPins;
        static readonly string Settings=Path.Combine(Folder,"dock.txt");

        public static void Read()
        {
            try { Parse(File.Exists(Settings)?File.ReadAllLines(Settings):new string[0]); }
            catch(IOException) { Parse(new string[0]); }
            catch(UnauthorizedAccessException) { Parse(new string[0]); }
        }
        internal static void Parse(string[] lines)
        {
            AutoHide=!lines.Contains("always-visible");
            AtTop=lines.Contains("top");
            HideTaskbar=lines.Contains("hide-windows-taskbar");
            VioletGlass=!lines.Contains("glass-frost");
            ShowMedia=!lines.Contains("hide-now-playing");
            DetectAi=!lines.Contains("disable-ai-detection");
            DetectGames=!lines.Contains("disable-game-detection");
            GameHud=!lines.Contains("hide-game-hud");
            AutoGameTools=lines.Contains("auto-game-tools");
            UsePresentMon=lines.Contains("presentmon-fallback");
            ShowPing=lines.Contains("show-internet-ping");
            HudCorner=1;
            DiscordId="";
            DiscordName=DiscordPresence.DefaultName;
            GlassTint=20;
            BlurSigma=lines.Contains("bar-blur=0")?0:16;
            foreach(string line in lines) {
                int corner;
                if(line.StartsWith("hud-corner=",StringComparison.Ordinal) &&
                   Int32.TryParse(line.Substring(11),out corner) && corner>=0 && corner<=3) HudCorner=corner;
                const string prefix="discord-app-id=";
                if(line.StartsWith(prefix,StringComparison.Ordinal) && DiscordPresence.ValidId(line.Substring(prefix.Length)))
                    DiscordId=line.Substring(prefix.Length);
                const string namePrefix="discord-name=";
                if(line.StartsWith(namePrefix,StringComparison.Ordinal)) {
                    string name=line.Substring(namePrefix.Length).Trim();
                    if(DiscordPresence.ValidName(name)) DiscordName=name;
                }
                int percent;
                if(line.StartsWith("glass-tint=",StringComparison.Ordinal) &&
                   Int32.TryParse(line.Substring(11),NumberStyles.Integer,CultureInfo.InvariantCulture,out percent))
                    GlassTint=Math.Max(MinTint,Math.Min(MaxTint,percent));
                float sigma;
                if(line.StartsWith("blur-sigma=",StringComparison.Ordinal) &&
                   Single.TryParse(line.Substring(11),NumberStyles.Float,CultureInfo.InvariantCulture,out sigma)
                   && !Single.IsNaN(sigma) && !Single.IsInfinity(sigma))
                    BlurSigma=Math.Max(0,Math.Min(MaxSigma,sigma));
            }
            ShareDiscord=DiscordId.Length!=0 && lines.Contains("discord-presence");
            SavedPins=lines.Contains("pins");
            Pins=lines.Where(x=>x.StartsWith("pin=",StringComparison.Ordinal)).Select(s=>s.Substring(4))
                .Where(id=>!String.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        }
        internal static string[] Serialize()
        {
            var lines=new List<string>();
            if(!AutoHide) lines.Add("always-visible");
            if(AtTop) lines.Add("top");
            if(HideTaskbar) lines.Add("hide-windows-taskbar");
            lines.Add("glass-tint="+GlassTint.ToString(CultureInfo.InvariantCulture));
            lines.Add("blur-sigma="+BlurSigma.ToString("0.#",CultureInfo.InvariantCulture));
            if(!VioletGlass) lines.Add("glass-frost");
            if(!ShowMedia) lines.Add("hide-now-playing");
            if(!DetectAi) lines.Add("disable-ai-detection");
            if(!DetectGames) lines.Add("disable-game-detection");
            if(!GameHud) lines.Add("hide-game-hud");
            if(AutoGameTools) lines.Add("auto-game-tools");
            if(UsePresentMon) lines.Add("presentmon-fallback");
            if(ShowPing) lines.Add("show-internet-ping");
            if(HudCorner!=1) lines.Add("hud-corner="+HudCorner.ToString(CultureInfo.InvariantCulture));
            if(DiscordName!=DiscordPresence.DefaultName && DiscordPresence.ValidName(DiscordName))
                lines.Add("discord-name="+DiscordName);
            if(DiscordPresence.ValidId(DiscordId)) {
                lines.Add("discord-app-id="+DiscordId);
                if(ShareDiscord) lines.Add("discord-presence");
            }
            if(SavedPins) { lines.Add("pins"); lines.AddRange(Pins.Select(x=>"pin="+x)); }
            return lines.ToArray();
        }
        public static void Save() { SaveTo(Settings); }

        internal static void SaveTo(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllLines(temp,Serialize());
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally {
                if(File.Exists(temp)) File.Delete(temp);
            }
        }

        public static void SetStartup(bool enabled)
        {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link=shell.CreateShortcut(Link);
            try {
                if(File.Exists(Link) && !String.Equals(link.TargetPath,Exe,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Another shortcut already uses the name ReWindow.");
                if(enabled) {
                    link.TargetPath=Exe;
                    link.Arguments="";
                    link.WorkingDirectory=Path.GetDirectoryName(Exe);
                    link.Description="ReWindow desktop bar";
                    link.Save();
                } else if(File.Exists(Link)) File.Delete(Link);
            } finally { Marshal.ReleaseComObject(link); Marshal.ReleaseComObject(shell); }
        }
    }
}
