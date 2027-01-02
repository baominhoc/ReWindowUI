using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ReWindow
{
    // Reproducible synthetic workload. No real window names, apps, or user settings.
    internal sealed partial class Dock
    {
        static void Drain()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
        }
        static void Collect()
        {
            Drain(); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Drain();
        }
        static void MeasureWork(string label,int iterations,Action<int> body)
        {
            for(int n=0;n<3;n++) body(n);
            Collect();
            var memory=AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
            var times=new double[iterations];
            var timer=new Stopwatch();
            for(int n=0;n<iterations;n++) {
                timer.Restart();
                body(n);
                timer.Stop();
                times[n]=timer.Elapsed.TotalMilliseconds;
                if(n%12==11) Drain();
            }
            var bytes=AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize-memory;
            Array.Sort(times);
            Console.WriteLine("{0,-22} samples={1,3} median={2:F3}ms p95={3:F3}ms allocated={4:F1}KiB/op",
                label,iterations,times[iterations/2],times[(int)Math.Ceiling(iterations*.95)-1],bytes/1024.0/iterations);
        }
        internal void PopulateFixture(int pinCount,int taskCount)
        {
            if(apps.Count==0) {
                var art=new DrawingImage(new GeometryDrawing(UI.Brush(UI.Lilac),null,new RectangleGeometry(new Rect(0,0,27,27),6,6)));
                art.Freeze();
                for(int i=0;i<200;i++) apps.Add(new LaunchItem {Title=(i%4==0?"Studio application with a long descriptive name ":"Program ")+i,Id="fixture-"+i,Icon=art});
                loaded=true;
            }
            pins=apps.Take(pinCount).ToList();
            tasks.Clear();
            for(int i=0;i<taskCount;i++) tasks.Add(new TaskItem {Title="Window "+i+" - Demo",Handle=(IntPtr)(9000+i),
                Minimized=i%3==0,Icon=apps[i%apps.Count].Icon});
            lastFocus=(IntPtr)9001;
            Windows.Cpu=31;Windows.Ram=56;cpu.Text="31%";ram.Text="56%";Clock();
        }
        internal static Size Layout(FrameworkElement element)
        {
            element.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            var size=element.DesiredSize;
            element.Arrange(new Rect(new Point(),size));
            element.UpdateLayout();
            return size;
        }
        internal void Benchmarks()
        {
            UI.Motion=false;
            AppDomain.MonitoringIsEnabled=true;
            area=new Rect(0,0,1920,1080);
            PopulateFixture(8,40);
            BuildBar();
            MeasureWork("change title + focus",120,i=>{
                tasks[1].Title="Window "+i;
                lastFocus=tasks[i%6].Handle;
                BuildBar();
                Layout(islands);
            });
            MeasureWork("open/close Start",30,i=>{ShowPage("apps"); Layout(flyout.Body);Dismiss();});
            MeasureWork("open/close switcher",30,i=>{ShowPage("tasks");Layout(flyout.Body);Dismiss();});
            MeasureWork("open/close clock",30,i=>{ShowPage("home");Layout(flyout.Body);Dismiss();});
            MeasureWork("open/close settings",20,i=>{ShowPage("quick");Layout(flyout.Body);Dismiss();});
            ShowPage("tasks");
            Layout(flyout.Body);
            MeasureWork("filter switcher",48,i=>{query.Text=i%2==0?"1":"";Layout(flyout.Body);});
            Dismiss();
            ShowPage("apps");
            Layout(flyout.Body);
            MeasureWork("filter Start",48,i=>{query.Text=i%2==0?"Studio":"";Layout(flyout.Body);});
            Dismiss();
            Collect();
            Console.WriteLine("Managed heap after test: {0:F1} MiB",GC.GetTotalMemory(false)/1048576.0);
        }

        // Measure the whole native popup lifecycle as a separate workload.
        // Offscreen, no activation, no changes to the signed-in profile.
        void NativePopup(string name)
        {
            ShowPage(name);
            flyout.ShowActivated=false;
            flyout.Topmost=false;
            flyout.Show();
            flyout.UpdateLayout();
            Drain();
        }

        internal void NativeBenchmarks()
        {
            UI.Motion=false;
            AppDomain.MonitoringIsEnabled=true;
            area=new Rect(-15000,-15000,1920,1080);
            PopulateFixture(8,40);
            BuildBar();
            MeasureWork("change title + focus",120,i=>{
                tasks[1].Title="Window "+i;
                lastFocus=tasks[i%6].Handle;
                BuildBar();
                Layout(islands);
            });
            foreach(var name in new[]{"apps","tasks","home","quick"}) {
                MeasureWork("native "+name,20,i=>{NativePopup(name);Dismiss();});
            }
            foreach(var name in new[]{"tasks","apps"}) {
                NativePopup(name);
                MeasureWork("type "+name,36,i=>{
                    query.Text=i%2==0?(name=="tasks"?"1":"Studio"):"";
                    flyout.UpdateLayout();Drain();
                });
                Dismiss();
            }
            Collect();
            Console.WriteLine("Native managed heap after test: {0:F1} MiB",GC.GetTotalMemory(false)/1048576.0);
        }

        internal static void Baseline(bool native=false)
        {
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            var dock=new Dock(delegate {});
            if(native) dock.NativeBenchmarks();else dock.Benchmarks();
            dock.Close();
            app.Shutdown();
        }
    }
    internal static class Benchmark
    {
        [STAThread] public static int Main(string[] args)
        {
            try { Dock.Baseline(args.Contains("--native")); return 0; }
            catch(Exception e) { Console.Error.WriteLine(e);return 1; }
        }
    }
}
