using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process,uint kind);

        static long[] ResourceSnapshot(string label)
        {
            Collect();
            using(var p=Process.GetCurrentProcess()) {
                var result=new long[] {GC.GetTotalMemory(false),p.PrivateMemorySize64,p.HandleCount,
                    GetGuiResources(p.Handle,0),GetGuiResources(p.Handle,1),Application.Current.Windows.Count};
                Console.WriteLine("{0}: managed={1:F1}MiB private={2:F1}MiB handles={3} GDI={4} USER={5} WPF={6}",
                    label,result[0]/1048576d,result[1]/1048576d,result[2],result[3],result[4],result[5]);
                return result;
            }
        }
        static void StressChecks()
        {
            var state=Profile.Serialize();
            Profile.Parse(new string[0]);
            var dock=new Dock(delegate {},new FakePlayback {Ready=true,Level=42},delegate {});
            dock.area=new Rect(-15000,-15000,1280,930);
            dock.PopulateFixture(8,100);
            dock.BuildBar();
            UI.Motion=false;
            var views=new[]{"quick","home","apps","tasks","system","minimized"};
            var weak=new List<WeakReference>();
            long[] initial=null,final=null;
            try {
                for(int n=0;n<550;n++) {
                    var name=views[n%views.Length];
                    dock.TestPanel(name);
                    if(n%11==0) weak.Add(new WeakReference(dock.flyout.Body));
                    if(dock.query!=null) {
                        dock.query.Text="1";dock.flyout.UpdateLayout();
                        dock.query.Text="";dock.flyout.UpdateLayout();
                    }
                    if(n%7==0) {
                        dock.ShowPage(name);
                        dock.flyout.UpdateLayout();
                    }
                    dock.tasks[0].Title="Synthetic title "+n;
                    dock.lastFocus=dock.tasks[n%dock.tasks.Count].Handle;
                    dock.BuildBar();
                    dock.Dismiss();
                    Require(dock.flyout==null && dock.outgoing==null,"Popup still alive after synchronous dismiss");
                    if(n==49) initial=ResourceSnapshot("After warm-up");
                    if(n==299) ResourceSnapshot("After 250");
                }
                final=ResourceSnapshot("After 500");
                int survivors=weak.Count(w=>w.IsAlive);
                Console.WriteLine("Closed views retained in sample: {0}/{1}",survivors,weak.Count);
                Require(survivors<=1 && final[5]==initial[5] && dock.idlePanels.Count==1 &&
                    dock.idlePanels[0].Body==null,"Closed popup retained");
                Require(final[0]-initial[0]<5*1024*1024 && final[2]-initial[2]<75 &&
                    final[3]-initial[3]<15 && final[4]-initial[4]<15,"Resource growth after popup cycles");
                UI.Motion=true;
                for(int i=0;i<60;i++) {
                    dock.TestPanel(views[i%views.Length]);
                    if(i%3==0) dock.Dismiss();
                }
                dock.Dismiss();
                WaitForAnimation(()=>dock.outgoing==null);
                Require(Application.Current.Windows.Count<=3 && dock.idlePanels.Count<=2 &&
                    dock.idlePanels.All(p=>p.Body==null && !p.IsVisible),"Extra active window after rapid switches");
                Console.WriteLine("Repeated open/filter/close and 60 animated switches passed");
                UI.Motion=false;
                var hidden=new Dock(delegate {},new FakePlayback(),delegate {});
                hidden.PopulateFixture(8,40);
                hidden.BuildBar();
                weak.Clear();
                for(int i=0;i<40;i++) {
                    hidden.ShowPage(i%2==0?"apps":"tasks");
                    Layout(hidden.flyout.Body);
                    weak.Add(new WeakReference(hidden.flyout.Body));
                    hidden.Dismiss();
                }
                Collect();
                Require(weak.Count(x=>x.IsAlive)<=1,"Hidden focus requests retained search results");
                hidden.Close();
                Console.WriteLine("Hidden search view lifetime passed");
            } finally {
                dock.Close();Profile.Parse(state);
            }
        }

        static void CatalogChecks()
        {
            var state=Profile.Serialize();
            Profile.Parse(new string[0]);
            var dock=new Dock(delegate {},new FakePlayback(),delegate {});
            dock.area=new Rect(-15000,-15000,1280,930);
            UI.Motion=false;
            try {
                var sw=Stopwatch.StartNew();
                dock.started=true;
                dock.BuildBar();
                dock.CatalogIfNeeded();
                dock.TestPanel("apps");
                var original=dock.query;
                original.Text="xyz_nonexistent";
                WaitForAnimation(()=>!dock.readingCatalog,18000);
                Console.WriteLine("Names ready: {0} items, {1}ms",dock.apps.Count,sw.ElapsedMilliseconds);
                Require(dock.loaded && dock.apps.Count>0 && dock.query.Text==original.Text,"Lost input while loading");
                dock.query.Text="";
                dock.flyout.UpdateLayout();
                WaitForAnimation(()=>dock.apps.Any(a=>a.IconRequested) && dock.apps.Where(a=>a.IconRequested).All(a=>a.Icon!=null),12000);
                int icons=dock.apps.Count(a=>a.Icon!=null);
                Require(dock.apps.Count<=25 || icons<25,"Loaded offscreen icons");
                Console.WriteLine("Visible icons ready: {0} of {1}, {2}ms",icons,dock.apps.Count,sw.ElapsedMilliseconds);
                var first=dock.activeResults.Items[0] as LaunchItem;
                Require(first!=null && first.Icon!=null && first.Icon.IsFrozen,"Worker icon unusable on WPF thread");
                var firstRow=(ListBoxItem)dock.activeResults.ItemContainerGenerator.ContainerFromIndex(0);
                Require(firstRow!=null && Visuals<Image>(firstRow).Any(i=>i.Source==first.Icon),"First loaded icon not displayed");
                dock.activeResults.ScrollIntoView(dock.activeResults.Items[dock.apps.Count-1]);
                WaitForAnimation(()=>dock.activeResults.ItemContainerGenerator.ContainerFromIndex(dock.apps.Count-1)!=null);
                var tail=(LaunchItem)dock.activeResults.Items[dock.apps.Count-1];
                WaitForAnimation(()=>tail.Icon!=null,12000);
                dock.Dismiss();
                dock.nextCatalogRefresh=DateTime.MinValue;
                dock.CatalogIfNeeded();
                WaitForAnimation(()=>!dock.readingCatalog,18000);
                Require(dock.apps.Contains(tail),"A catalog refresh reloaded an unchanged icon");
                Console.WriteLine("Live shell catalog, asynchronous loading, scroll and refresh passed");
            } finally {dock.Close();Profile.Parse(state);}
        }

        static void HostChecks()
        {
            var state=Profile.Serialize();
            var motion=UI.Motion;
            Profile.Parse(new string[]{"always-visible"});
            var windowCount=Application.Current.Windows.Count;
            try {
                for(int run=0;run<4;run++) {
                    UI.Motion=run%2!=0;
                    int saves=0;
                    var dock=new Dock(delegate {},new FakePlayback{Level=25,Ready=true},()=>saves++);
                    dock.Topmost=false;
                    dock.area=new Rect(-15000,-15000,1440,900);
                    dock.Left=dock.area.Left;dock.Top=dock.area.Top;
                    dock.Loaded+=delegate {dock.edge.Stop();};
                    dock.Show();
                    WaitForAnimation(()=>dock.rendered);
                    if(run==1) {
                        WaitForAnimation(()=>dock.loaded && dock.tasks.Count>0);
                        var size=dock.Width;
                        for(int pass=0;pass<5;pass++) {
                            dock.Fold();
                            WaitForAnimation(()=>dock.folded);
                            Require(dock.Width==112 && dock.Height==6,"Native dock did not fold to the hint");
                            dock.Reveal();
                            WaitForAnimation(()=>dock.barSurface.CacheMode==null);
                            Require(dock.islands.IsVisible && dock.islands.ActualWidth>250 &&
                                dock.islands.ActualWidth<=dock.Width && Math.Abs(size-dock.Width)<140,
                                "Native dock clipped after reveal, initial="+size+", actual="+dock.islands.ActualWidth+", host="+dock.Width);
                            if(UI.Transparency && Environment.OSVersion.Version.Build>=19041)
                                Require(dock.frost.Handle!=IntPtr.Zero && IsWindowVisible(dock.frost.Handle),"Blur not restored after fold");
                        }
                        Console.WriteLine("Five native fold/reveal cycles passed");
                        dock.CheckIslandHost();
                    }
                    // Exercise the live dock's callbacks. Keep test windows
                    // non-activating so they cannot steal focus while we work.
                    var first=dock.CreatePopup("home");
                    var next=dock.CreatePopup("quick");
                    first.Topmost=next.Topmost=false;
                    first.ShowActivated=next.ShowActivated=false;
                    dock.idlePanels.Add(first);dock.idlePanels.Add(next);
                    dock.Toggle("home");
                    Require(dock.flyout!=null && dock.flyout.Owner==dock && dock.flyout.IsVisible,"Native home not owned");
                    dock.Toggle("quick");
                    Require(dock.page=="quick" && dock.flyout.IsVisible,"Replacing owned popup failed");
                    dock.QueueSave();
                    if(run>=2) dock.Dismiss();
                    dock.Close();
                    Drain();
                    Require(saves==1 && !dock.saveTimer.IsEnabled,"Unsaved settings on exit");
                    Require(!dock.edge.IsEnabled && !dock.tick.IsEnabled && !dock.health.IsEnabled &&
                        dock.frost.Handle==IntPtr.Zero && dock.idlePanels.Count==0 && dock.outgoing==null &&
                        dock.flyout==null,"Live resources remaining after dock close");
                    Require(Application.Current.Windows.Count==windowCount,"Host retained a WPF window");
                }
                Console.WriteLine("Native host close during startup, open popup, outgoing animation and pending save passed");
            } finally {UI.Motion=motion;Profile.Parse(state);}
        }
    }
}
