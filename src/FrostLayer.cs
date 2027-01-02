using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using CompositionTarget=System.Windows.Media.CompositionTarget;

namespace ReWindow
{
    // The window-wide blur policy ignores complex window regions. Instead, attach
    // a backdrop brush only to individual rounded composition visuals.
    internal sealed partial class FrostLayer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct Accent { public int State,Flags,Color,Animation; }
        [StructLayout(LayoutKind.Sequential)]
        struct Attribute { public int Id; public IntPtr Value; public UIntPtr Size; }
        [StructLayout(LayoutKind.Sequential)]
        struct QueueOptions { public int Size,Thread,Apartment; }
        [ComImport,Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface DesktopInterop {
            void CreateDesktopWindowTarget(IntPtr handle,[MarshalAs(UnmanagedType.Bool)] bool top,out IntPtr result);
        }
        [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(QueueOptions options,out IntPtr controller);
        [DllImport("user32.dll")] static extern bool SetWindowCompositionAttribute(IntPtr h,ref Attribute data);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Bounds value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
        // A single dispatcher queue lives for the WPF UI thread's lifetime.
        static DispatcherQueueController queue;
        Compositor compositor;
        DesktopWindowTarget target;
        global::Windows.UI.Composition.ContainerVisual root;
        CompositionBackdropBrush brush;
        CompositionEffectFactory factory;
        CompositionEffectBrush gaussian;
        float appliedSigma=-1;
        readonly List<SpriteVisual> sprites=new List<SpriteVisual>();

        readonly Window host;
        readonly RevealMotion motion;
        HwndSource source;
        GlassSurface[] panes=new GlassSurface[0];
        bool pending,tracking,disabled,visible;
        internal IntPtr Handle { get { return source==null?IntPtr.Zero:source.Handle; } }

        public FrostLayer(Window host,RevealMotion motion)
        {
            this.host=host;
            this.motion=motion;
            disabled=!UI.Transparency || Environment.OSVersion.Version.Build<19041;
            host.Closed+=delegate {Dispose();};
            host.IsVisibleChanged+=delegate {if(host.IsVisible) Request();else Hide();};
            host.SourceInitialized+=delegate {Request();};
            host.ContentRendered+=delegate {Request();};
            host.LocationChanged+=delegate {Request();};
            host.SizeChanged+=delegate {Request();};
            host.StateChanged+=delegate {Request();};
            motion.MotionStarted+=Track;
        }

        public void SetPanes(params GlassSurface[] value)
        {
            panes=value;
            Request();
        }

        internal void Request()
        {
            if(disabled || pending || !host.IsVisible) return;
            pending=true;
            host.Dispatcher.BeginInvoke(new Action(delegate {pending=false;Update();}),DispatcherPriority.Loaded);
        }

        // Subscribe for the duration of a transition only. There is no per-frame
        // work when the dock is stationary.
        void Track()
        {
            if(disabled || tracking || !host.IsVisible) return;
            tracking=true;
            CompositionTarget.Rendering+=Frame;
        }

        void Frame(object sender,EventArgs args)
        {
            if(motion.CacheMode==null) Untrack();
            Update();
        }
        void Untrack()
        {
            if(tracking) CompositionTarget.Rendering-=Frame;
            tracking=false;
        }

        bool Create()
        {
            const int popup=unchecked((int)0x80000000);
            const int tool=0x80,noActivate=0x08000000,transparent=0x20,topmost=8;
            var options=new HwndSourceParameters("ReWindow frost") {
                WindowStyle=popup,ExtendedWindowStyle=tool|noActivate|transparent|(host.Topmost?topmost:0),
                UsesPerPixelOpacity=true,Width=1,Height=1
            };
            source=new HwndSource(options);
            source.SizeToContent=SizeToContent.Manual;
            source.RootVisual=new Border {Background=Brushes.Transparent};

            // Enable sampling behind our host. Do not enable blur on the HWND.
            const int accentPolicy=19,enableHostBackdrop=5;
            var accent=new Accent {State=enableHostBackdrop};
            int size=Marshal.SizeOf(accent);
            var data=new Attribute {Id=accentPolicy,Size=(UIntPtr)size,Value=Marshal.AllocHGlobal(size)};
            try {
                Marshal.StructureToPtr(accent,data.Value,false);
                if(!SetWindowCompositionAttribute(Handle,ref data)) return false;
            } finally {Marshal.FreeHGlobal(data.Value);}

            IntPtr raw;
            if(queue==null && DispatcherQueue.GetForCurrentThread()==null) {
                var optionsForThread=new QueueOptions {Size=Marshal.SizeOf(typeof(QueueOptions)),Thread=2,Apartment=2};
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(optionsForThread,out raw));
                try {queue=(DispatcherQueueController)Marshal.GetObjectForIUnknown(raw);}
                finally {Marshal.Release(raw);}
            }
            compositor=new Compositor();
            ((DesktopInterop)(object)compositor).CreateDesktopWindowTarget(Handle,true,out raw);
            try {target=(DesktopWindowTarget)Marshal.GetObjectForIUnknown(raw);}
            finally {Marshal.Release(raw);}
            root=compositor.CreateContainerVisual();
            target.Root=root;
            // This transparent composition target already has backdrop sampling
            // enabled. The host brush would add a fixed Windows blur before
            // our Gaussian, so even the first step would erase fine details.
            brush=compositor.CreateBackdropBrush();
            factory=compositor.CreateEffectFactory(new GaussianBlur(),new[]{GaussianBlur.Amount});
            gaussian=factory.CreateBrush();
            gaussian.SetSourceParameter(GaussianBlur.Input,brush);
            return true;
        }

        bool Clip()
        {
            double dpi=VisualTreeHelper.GetDpi(host).DpiScaleX;
            int count=0;
            foreach(var pane in panes) {
                if(!pane.IsVisible || !host.IsAncestorOf(pane)) continue;
                Rect rect=pane.TransformToAncestor(host).TransformBounds(new Rect(pane.RenderSize));
                if(rect.Width<4 || rect.Height<4) continue;
                if(sprites.Count==count) {
                    var item=compositor.CreateSpriteVisual();
                    item.Brush=gaussian;
                    item.Clip=compositor.CreateGeometricClip(compositor.CreateRoundedRectangleGeometry());
                    root.Children.InsertAtTop(item);
                    sprites.Add(item);
                }
                var sprite=sprites[count++];
                // A one-physical-pixel inset keeps the antialiased rim clear.
                float w=(float)(rect.Width*dpi)-2, h=(float)(rect.Height*dpi)-2;
                sprite.Offset=new Vector3((float)(rect.Left*dpi)+1,(float)(rect.Top*dpi)+1,0);
                sprite.Size=new Vector2(w,h);
                var mask=(CompositionRoundedRectangleGeometry)((CompositionGeometricClip)sprite.Clip).Geometry;
                mask.Size=sprite.Size;
                // Use the painted radius, including the HUD's Viewbox scale.
                // A half-height mask would turn a rectangular HUD into a pill.
                double scale=Math.Min(rect.Width/pane.RenderSize.Width,rect.Height/pane.RenderSize.Height);
                float radius=(float)(pane.CornerRadius.TopLeft*scale*dpi)-1;
                mask.CornerRadius=new Vector2(Math.Max(0,Math.Min(radius,Math.Min(w,h)/2)));
                sprite.IsVisible=true;
            }
            for(int i=count;i<sprites.Count;i++) sprites[i].IsVisible=false;
            root.Opacity=(float)motion.Opacity;
            RefreshBlur();
            return count>0;
        }

        // Keep the backdrop fully present at every nonzero radius. Only the
        // entrance and exit animation affects its opacity.
        public void RefreshBlur()
        {
            if(root==null || gaussian==null || appliedSigma==Profile.BlurSigma) return;
            try {
                root.IsVisible=Profile.BlurSigma>0;
                gaussian.Properties.InsertScalar(GaussianBlur.Amount,Profile.BlurSigma);
                appliedSigma=Profile.BlurSigma;
            } catch(COMException) {Dispose();}
              catch(ObjectDisposedException) {Dispose();}
        }

        void Update()
        {
            if(disabled) return;
            if(!host.IsVisible || !motion.IsVisible || motion.Opacity<0.22 ||
               host.WindowState==WindowState.Minimized || panes.Length==0) {Hide();return;}
            var front=new WindowInteropHelper(host).Handle;
            Bounds b;
            if(front==IntPtr.Zero || !GetWindowRect(front,out b)) {Hide();return;}
            try {
                if(source==null && !Create()) {Dispose();return;}
                const uint showNoActivate=0x0040|0x0010|0x0200;
                if(!Clip() || disabled || !SetWindowPos(Handle,front,b.Left,b.Top,b.Right-b.Left,b.Bottom-b.Top,showNoActivate)) {
                    Hide();return;
                }
                visible=true;
            } catch(EntryPointNotFoundException) { Dispose(); }
              catch(DllNotFoundException) { Dispose(); }
              catch(InvalidCastException) { Dispose(); }
              catch(COMException) { Dispose(); }
              catch(NotSupportedException) { Dispose(); }
              catch(Win32Exception) { Dispose(); }
              catch(InvalidOperationException) { Dispose(); }
        }

        void Hide()
        {
            if(!visible) return;
            if(Handle!=IntPtr.Zero) ShowWindow(Handle,0);
            visible=false;
        }
        public void Dispose()
        {
            disabled=true;
            Untrack();
            motion.MotionStarted-=Track;
            Hide();
            if(target!=null) {target.Dispose();target=null;}
            if(gaussian!=null) {gaussian.Dispose();gaussian=null;}
            if(factory!=null) {factory.Dispose();factory=null;}
            if(brush!=null) {brush.Dispose();brush=null;}
            if(compositor!=null) {compositor.Dispose();compositor=null;}
            root=null;
            sprites.Clear();
            if(source!=null) {source.Dispose();source=null;}
        }
    }
}
