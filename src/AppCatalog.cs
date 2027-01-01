using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReWindow
{
    // One STA for Shell work. It goes away after scrolling stops and is
    // recreated only when an uncached item or a catalog refresh needs it.
    internal sealed class ShellQueue : IDisposable
    {
        readonly Queue<Action> pending=new Queue<Action>();
        bool running, disposed;

        public void Enqueue(Action job)
        {
            lock(pending) {
                if(disposed) return;
                pending.Enqueue(job);
                if(running) {
                    Monitor.Pulse(pending);
                    return;
                }
                var worker=new Thread(Run) {IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="ReWindow catalog"};
                worker.SetApartmentState(ApartmentState.STA);
                running=true;
                worker.Start();
            }
        }
        void Run()
        {
            while(true) {
                Action job;
                lock(pending) {
                    if(!disposed && pending.Count==0) Monitor.Wait(pending,3000);
                    if(disposed || pending.Count==0) {running=false;return;}
                    job=pending.Dequeue();
                }
                job();
            }
        }
        public void Dispose()
        {
            lock(pending) {
                disposed=true;
                pending.Clear();
                Monitor.Pulse(pending);
            }
        }
    }

    internal sealed partial class Dock
    {
        readonly ShellQueue catalog=new ShellQueue();
        bool readingCatalog;
        DateTime nextCatalogRefresh;
        static readonly ImageSource MissingIcon=Placeholder();

        static ImageSource Placeholder()
        {
            var drawing=new DrawingGroup();
            using(var c=drawing.Open()) {
                c.DrawRoundedRectangle(UI.Brush("#3CFFFFFF"),new Pen(UI.Brush(UI.Dim),1),new Rect(0,0,24,24),5,5);
                c.DrawLine(new Pen(UI.Brush(UI.Dim),1.5),new Point(4,7),new Point(20,7));
            }
            drawing.Freeze();
            var icon=new DrawingImage(drawing);
            icon.Freeze();
            return icon;
        }

        void CatalogIfNeeded()
        {
            if(!started || quitting || readingCatalog || DateTime.UtcNow<nextCatalogRefresh) return;
            readingCatalog=true;
            catalog.Enqueue(delegate {
                List<LaunchItem> all=null;
                try { all=Library.Read(false); }
                catch(Exception ex) {System.Diagnostics.Trace.WriteLine(ex.GetType().Name);}
                if(Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(new Action(delegate {
                    readingCatalog=false;
                    if(quitting) return;
                    if(all==null || all.Count==0) {
                        nextCatalogRefresh=DateTime.UtcNow.AddSeconds(5);
                        if(!loaded) SetApps(new List<LaunchItem>());
                        return;
                    }
                    nextCatalogRefresh=DateTime.UtcNow.AddMinutes(1);
                    if(apps.Count>0) {
                        var old=apps.ToDictionary(a=>a.Id,StringComparer.OrdinalIgnoreCase);
                        for(int i=0;i<all.Count;i++) {
                            LaunchItem prior;
                            if(old.TryGetValue(all[i].Id,out prior) && prior.Title==all[i].Title)
                                all[i]=prior;
                        }
                        if(all.SequenceEqual(apps)) return;
                    }
                    SetApps(all);
                }),DispatcherPriority.Background);
            });
        }

        FrameworkElement AppIcon(LaunchItem item,double size)
        {
            if(item.Icon!=null) return UI.Icon(item.Icon,size);
            var icon=(Image)UI.Icon(MissingIcon,size);
            icon.SetBinding(Image.SourceProperty,new Binding("Icon") {Source=item,TargetNullValue=MissingIcon});
            if(!item.IconRequested && started && !quitting) {
                item.IconRequested=true;
                catalog.Enqueue(delegate {
                    ImageSource source=null;
                    try { source=Library.ReadIcon(item.Id); }
                    catch(Exception ex) {System.Diagnostics.Trace.WriteLine(ex.GetType().Name);}
                    if(source!=null && !Dispatcher.HasShutdownStarted)
                        Dispatcher.BeginInvoke(new Action(delegate {if(!quitting) item.Icon=source;}),DispatcherPriority.Background);
                });
            }
            return icon;
        }
    }
}
