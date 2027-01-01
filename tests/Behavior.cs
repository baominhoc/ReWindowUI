using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        sealed class FakePlayback : IPlayback
        {
            public int Level {get;set;}
            public bool Muted {get;set;}
            public bool Ready {get;set;}
            public int Writes;
            public void Update(int? level=null,bool toggle=false)
            {
                if(toggle || level.HasValue) Writes++;
                if(!Ready) return;
                if(toggle) Muted=!Muted;
                if(level.HasValue) {
                    if(level>0) Muted=false;
                    Level=level.Value;
                }
            }
        }

        static IEnumerable<T> Visuals<T>(DependencyObject node) where T:DependencyObject
        {
            if(node is T) yield return (T)node;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                foreach(var item in Visuals<T>(VisualTreeHelper.GetChild(node,i))) yield return item;
        }
        static T Named<T>(DependencyObject node,string name) where T:FrameworkElement
        {
            var elements=Visuals<T>(node).Where(x=>AutomationProperties.GetName(x).StartsWith(name,StringComparison.Ordinal)).ToList();
            Require(elements.Count==1,"Missing or duplicate control: "+name+" ("+elements.Count+")");
            return elements[0];
        }
        static void Click(Button button)
        {
            Require(button.IsEnabled,"Disabled action: "+AutomationProperties.GetName(button));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void Press(FrameworkElement element,Key key)
        {
            var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(element),0,key) {
                RoutedEvent=Keyboard.PreviewKeyDownEvent
            };
            element.RaiseEvent(args);
        }

        static void ProfileChecks()
        {
            var saved=Profile.Serialize();
            string file=Path.Combine(Path.GetTempPath(),"ReWindow-test-"+Guid.NewGuid().ToString("N")+".txt");
            var culture=CultureInfo.CurrentCulture;
            try {
                CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("vi-VN");
                Profile.Parse(new[]{"pins","pin=ONE","pin=one","pin=","pin=  ","pin=two","glass-tint=900",
                    "blur-sigma=0.6","top","hide-windows-taskbar","always-visible","glass-frost"});
                Require(Profile.SavedPins && Profile.Pins.SequenceEqual(new[]{"ONE","two"}),"Duplicate or blank pins");
                Require(!Profile.AutoHide && Profile.AtTop && Profile.HideTaskbar && !Profile.VioletGlass,"Lost preferences");
                Require(Profile.GlassTint==Profile.MaxTint && Profile.BlurSigma==0.6f,"Locale-specific blur or invalid tint");
                Profile.SaveTo(file);
                var first=File.ReadAllLines(file);
                Require(first.Contains("blur-sigma=0.6"),"Non-invariant decimal");
                Profile.Parse(first);
                Require(Profile.Serialize().SequenceEqual(first),"Profile not stable");
                Profile.Parse(new[]{"pins","bar-blur=0","blur-sigma=NaN","glass-tint=-8"});
                Require(Profile.GlassTint==Profile.MinTint && Profile.BlurSigma==0 && !Profile.AtTop && Profile.Pins.Count==0,
                    "Legacy blur or pin reset failed");
                bool failed=false;
                using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
                    try {Profile.SaveTo(file);}
                    catch(IOException){failed=true;}
                    catch(UnauthorizedAccessException){failed=true;}
                }
                Require(failed && first.SequenceEqual(File.ReadAllLines(file)),"Write failure damaged old profile");
                Profile.SaveTo(file);
                Require(File.ReadAllLines(file).SequenceEqual(Profile.Serialize()),"Settings not replaced");
                Require(Directory.GetFiles(Path.GetDirectoryName(file),Path.GetFileName(file)+".*.tmp").Length==0,"Temporary file leaked");
                Profile.Parse(new[]{"glass-tint=bad","blur-sigma=Infinity"});
                Require(Profile.GlassTint==20 && Profile.BlurSigma==16,"Defaults not recovered");
                Console.WriteLine("Profile round trip, locale, migration, bad values and interrupted save passed");
            } finally {
                Profile.Parse(saved);
                CultureInfo.CurrentCulture=culture;
                if(File.Exists(file)) File.Delete(file);
            }
        }

        static void TimerChecks()
        {
            var elapsed=TimeSpan.Zero;
            var timer=new FocusTimer(()=>elapsed);
            foreach(int minutes in new[]{15,25,45}) {
                timer.Reset(minutes);
                timer.Toggle();
                elapsed+=TimeSpan.FromMilliseconds(1200);
                Require(!timer.Advance() && timer.Display==(minutes-1)+":59","Countdown rounding");
                timer.Toggle();
                Require(timer.Paused && !timer.Running,"Pause state missing");
                var left=timer.Remaining;
                elapsed+=TimeSpan.FromHours(4);
                Require(!timer.Advance() && timer.Remaining==left,"Timer ran during pause");
                timer.Toggle();
                elapsed+=left;
                Require(timer.Advance() && !timer.Advance() && timer.Announcing && timer.Display=="00:00","Timer fired twice or not at all");
                elapsed+=TimeSpan.FromSeconds(31);
                Require(!timer.Announcing && timer.Finished,"Completion badge never cleared");
                timer.Toggle();
                Require(timer.Remaining.TotalMinutes==minutes && timer.Running,"Restart failed");
                elapsed+=TimeSpan.FromMinutes(minutes);
                timer.Toggle();
                Require(timer.Finished && !timer.Paused,"Pause on completion boundary");
            }
            Console.WriteLine("Timer controls, long pauses, restart and completion boundary passed");
        }

        void TestPanel(string name)
        {
            ShowPage(name);
            if(!flyout.IsVisible) {
                flyout.Topmost=false;
                flyout.ShowActivated=false;
                flyout.Show();
            }
            flyout.UpdateLayout();
            Drain();
        }

        void CheckPlayback(FakePlayback device)
        {
            TestPanel("quick");
            var panel=flyout.Body;
            var volume=Named<Slider>(panel,"Playback volume");
            Require(volume.Value==50 && device.Writes==0,"Opening Quick settings changed volume");
            device.Level=78;
            ReadVolume();
            Require(volume.Value==78 && device.Writes==0,"External volume not synced");
            volume.Value=31;
            Require(device.Level==31 && device.Writes==1,"Volume wrote more than once");
            Click(Named<Button>(panel,"Mute"));
            Require(device.Muted && device.Writes==2,"Mute did not toggle");
            device.Level=98;
            AdjustVolume(5);
            Require(!device.Muted && volume.Value==100 && device.Level==100 && device.Writes==3,"Wheel used stale volume");
            device.Ready=false;
            ReadVolume();
            AdjustVolume(-2);
            Require(!volume.IsEnabled && !Named<Button>(panel,"No playback").IsEnabled && device.Writes==3,
                "Disconnected device was still interactive");
            device.Ready=true;
            device.Level=9;
            ReadVolume();
            Require(volume.IsEnabled && volume.Value==9 && device.Writes==3,"Failed to reconnect");
            Dismiss();
            Console.WriteLine("Volume, mute, external change, disconnect and reconnect passed with a simulated output");
        }

        void CheckQuick(Func<int> writes)
        {
            TestPanel("quick");
            var panel=flyout.Body;
            var scroll=UI.FindScroll(panel);
            Require(scroll!=null && scroll.ScrollableHeight>0,"Small quick settings should scroll");
            scroll.ScrollToEnd();
            WaitForAnimation(()=>scroll.VerticalOffset>0);
            var offset=scroll.VerticalOffset;
            int before=writes();
            Click(Named<Button>(panel,"Hide when covered"));
            Require(!Profile.AutoHide && scroll.VerticalOffset==offset && panel==flyout.Body && writes()==before+1,
                "Toggle reset Quick settings");
            Click(Named<Button>(panel,"Place at top"));
            Require(Profile.AtTop && flyout.Top>=area.Top && flyout.Top+flyout.Height<=area.Bottom,"Top placement");
            Click(Named<Button>(panel,"Frost glass"));
            Require(!Profile.VioletGlass && panel==flyout.Body && scroll.VerticalOffset==offset,"Glass switch reset the view");
            var blur=Named<Slider>(panel,"Gaussian blur");
            before=writes();
            for(int i=1;i<=15;i++) blur.Value=i;
            blur.Value=6;
            Require(Profile.BlurSigma==.6f && writes()==before,"Slider flush on every change");
            WaitForAnimation(()=>writes()==before+1);
            Require(!saveTimer.IsEnabled,"Save timer left running");
            var transparency=Named<Slider>(panel,"Transparency");
            transparency.Value=93;
            Require(Profile.GlassTint==7 && Profile.BlurSigma==.6f,"Glass controls coupled");
            SaveNow();
            Dismiss();
            Console.WriteLine("Quick settings scroll, placement, theme, independent sliders and coalesced storage passed");
        }

        void CheckSwitcher()
        {
            var snapshots=tasks.Select(x=>new TaskItem{Handle=x.Handle,Title=x.Title,Icon=x.Icon}).ToList();
            var original=islands.Children.Cast<GlassSurface>().ToArray();
            int n=tasks.Count;
            ApplyTasks(snapshots,snapshots[n-1].Handle);
            Require(original.SequenceEqual(islands.Children.Cast<GlassSurface>()),"Focus rebuilt all islands");
            Require(taskButtons.Any(slot=>(string)slot.Control.ToolTip==snapshots[n-1].Title),"Overflow hides foreground app");
            TestPanel("tasks");
            var initial=activeResults;
            Press(query,Key.Up);
            Require(initial.SelectedIndex==n-1,"Up did not wrap");
            Press(query,Key.Down);
            Press(query,Key.PageDown);
            Require(initial.SelectedIndex==5,"Down/PageDown failed");
            query.Text="needle";
            Require(initial.Items.Count==0,"Unexpected result");
            snapshots[0].Title="Needle in a haystack";
            snapshots[1].Title="Needle 2";
            ApplyTasks(snapshots,IntPtr.Zero);
            Require(initial==activeResults && initial.Items.Count==2 && query.Text=="needle","Switcher filter went stale");
            Press(query,Key.Down);
            var selected=initial.SelectedItem;
            snapshots.RemoveAt(0);
            ApplyTasks(snapshots,IntPtr.Zero);
            Require(initial.Items.Count==1 && initial.SelectedItem==selected,"Window removed or selection lost");
            snapshots[0].Pid=987;
            ApplyTasks(snapshots,IntPtr.Zero);
            Require(initial.SelectedItem!=selected,"Reused HWND kept previous process");
            snapshots.Clear();
            ApplyTasks(snapshots,IntPtr.Zero);
            Press(query,Key.Enter);
            Require(initial.Items.Count==0 && flyout!=null,"No-match Enter closed switcher");
            Press(query,Key.Escape);
            Require(flyout==null && activeResults==null && refreshSwitcher==null,"Escape left stale results");
            Console.WriteLine("Switcher live search, focus, keyboard, overflow, removal and handle reuse passed");
        }

        void CheckApps()
        {
            TestPanel("apps");
            var list=activeResults;
            Require(list.Items.Count==apps.Count,"Loaded apps missing");
            query.Text="Studio";
            query.Select(1,3);
            Press(query,Key.Down);
            var selection=list.SelectedItem;
            SetWorkArea(new Rect(-15000,-15000,360,475));
            flyout.UpdateLayout();
            Drain();
            Require(query.Text=="Studio" && query.SelectionStart==1 && query.SelectionLength==3 &&
                activeResults.SelectedItem==selection,"Search/selection lost across resize");
            Require(flyout.Left>=area.Left && flyout.Left+flyout.Width<=area.Right &&
                flyout.Top>=area.Top && flyout.Top+flyout.Height<=area.Bottom,"Popup did not reflow");
            query.Text="xyz-no-app";
            Press(query,Key.Enter);
            Require(flyout!=null && activeResults.Items.Count==0,"Empty Enter launched an app");
            query.Text="";
            Pin(apps[7]);
            Require(pins.Count==7 && Profile.Pins.Count==7,"Unpin failed");
            Pin(apps[9]);
            Require(pins.Count==8 && Profile.Pins[7]==apps[9].Id,"Repin failed");
            var disabled=(Button)((Grid)AppRow(apps[8])).Children[1];
            Require(!disabled.IsEnabled,"Pin limit still launches a modal");
            var first=pins[0];
            MovePin(first,4,IconPitch*10);
            Require(pins[3]==first && Profile.Pins[3]==first.Id && pins[7]==apps[9],"Drag moved past last visible slot");
            MovePin(first,4,-IconPitch*0.4);
            Require(pins[3]==first,"Tiny drag changed order");
            MovePin(first,4,-IconPitch*0.5);
            Require(pins[2]==first,"Half-slot drag did not commit");
            MovePin(first,4,-IconPitch*12);
            Require(pins[0]==first && Profile.Pins[0]==first.Id,"Left bound changed order");
            Dismiss();
            Console.WriteLine("Launch search preservation, resize, pins, limit and no-match actions passed");
        }

        static void BehaviorChecks()
        {
            var state=Profile.Serialize();
            bool motion=UI.Motion;
            UI.Motion=false;
            ProfileChecks();
            TimerChecks();
            Profile.Parse(new string[0]);
            var device=new FakePlayback{Ready=true,Level=50};
            int writes=0;
            var dock=new Dock(delegate {},device,()=>writes++);
            try {
                dock.area=new Rect(-15000,-15000,1024,520);
                dock.PopulateFixture(8,80);
                dock.BuildBar();
                dock.CheckPlayback(device);
                dock.CheckQuick(()=>writes);
                dock.CheckSwitcher();
                dock.CheckApps();
                dock.month=new DateTime(2028,2,1);
                dock.MoveMonth(-1);
                Require(dock.month==new DateTime(2028,1,1),"Calendar month navigation failed");
                dock.MoveMonth(-1);
                Require(dock.month==new DateTime(2027,12,1),"Calendar year transition failed");
                dock.month=DateTime.MinValue;
                dock.MoveMonth(-1);dock.ShowPage("home");
                dock.month=new DateTime(9999,12,1);
                dock.MoveMonth(1);dock.ShowPage("home");
                dock.Dismiss();
                Console.WriteLine("Calendar navigation and year bounds passed");
            } finally {
                dock.Close();
                UI.Motion=motion;Profile.Parse(state);
            }
        }
    }
}
