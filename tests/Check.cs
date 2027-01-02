using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        static void Require(bool ok,string msg) { if(!ok) throw new Exception(msg); }
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string name,string title);

        static void CheckGlassTint()
        {
            if(!UI.Transparency) return;
            var glass=(GlassSurface)UI.Glass(UI.Space(0));
            glass.Measure(new Size(188,54));
            glass.Arrange(new Rect(0,0,188,54));
            int old=Profile.GlassTint;
            Func<int,int> opacity=delegate(int percent) {
                Profile.GlassTint=percent;
                glass.InvalidateVisual();glass.UpdateLayout();
                var image=new RenderTargetBitmap(188,54,96,96,PixelFormats.Pbgra32);
                image.Render(glass);
                var pixel=new byte[4];
                image.CopyPixels(new Int32Rect(90,25,1,1),pixel,4,0);
                return pixel[3];
            };
            int light=opacity(Profile.MinTint),medium=opacity(old),dark=opacity(Profile.MaxTint);
            Profile.GlassTint=old;
            Require(light<medium && medium<dark && dark-light>70,"Glass tint does not adjust transparency");
            Require(Math.Abs(medium-255.0*old/100)<3,"Extra layers cover the glass");
            var popup=UI.Glass(UI.Space(0),true);
            popup.Measure(new Size(320,200));
            popup.Arrange(new Rect(0,0,320,200));
            var rendered=new RenderTargetBitmap(320,200,96,96,PixelFormats.Pbgra32);
            popup.UpdateLayout();
            rendered.Render(popup);
            foreach(int x in new[]{30,160,280}) {
                var pixel=new byte[4];
                rendered.CopyPixels(new Int32Rect(x,100,1,1),pixel,4,0);
                Require(Math.Abs(pixel[3]-medium)<3,"Popup opacity does not match bar opacity");
            }
            Console.WriteLine("Glass tint alpha {0}, {1}, {2}",light,medium,dark);
            // The thin top edge catches the light off-center and fades away.
            var rim=UI.Glass(UI.Space(0),true);
            rim.Measure(new Size(500,260));
            rim.Arrange(new Rect(0,0,500,260));
            rim.UpdateLayout();
            var edgeTarget=new RenderTargetBitmap(500,260,96,96,PixelFormats.Pbgra32);
            edgeTarget.Render(rim);
            var edgeRow=new byte[500*4];
            edgeTarget.CopyPixels(new Int32Rect(0,0,500,1),edgeRow,edgeRow.Length,0);
            var edgeAlpha=Enumerable.Range(45,410).Select(i=>(int)edgeRow[i*4+3]).ToArray();
            Require(edgeAlpha.Max()-edgeAlpha.Min()>55 && edgeAlpha.Max()<250,"Missing soft rim highlights");
            Console.WriteLine("Rim alpha range: {0} to {1}",edgeAlpha.Min(),edgeAlpha.Max());
        }

        void CheckFrost()
        {
            if(!UI.Transparency || Environment.OSVersion.Version.Major<10) return;
            var w=new Window {Left=-12000,Top=-12000,Width=300,Height=78,ShowActivated=false,
                WindowStyle=WindowStyle.None,ShowInTaskbar=false,AllowsTransparency=true,Background=Brushes.Transparent};
            var wrapper=new RevealMotion(0.96,48,true);
            var left=(GlassSurface)UI.Glass(UI.Text("One"));
            var right=(GlassSurface)UI.Glass(UI.Text("Two"));
            left.Width=right.Width=132;
            wrapper.Child=UI.Row(left,right);
            w.Content=wrapper;
            var layer=new FrostLayer(w,wrapper);
            layer.SetPanes(left,right);
            w.Show();
            WaitForAnimation(()=>layer.Handle!=IntPtr.Zero && IsWindowVisible(layer.Handle));
            Require((GetWindowLong(layer.Handle,-20)&0x08080020)==0x08080020,"Backdrop accepts clicks or focus");
            var target=new RenderTargetBitmap(300,78,96,96,PixelFormats.Pbgra32);
            target.Render(wrapper);
            Func<int,int,byte> alpha=(x,y)=>{
                var pixel=new byte[4];
                target.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
                return pixel[3];
            };
            Require(alpha(70,39)>0 && alpha(210,39)>0,"Missing glass");
            Require(alpha(140,39)==0 && alpha(5,13)==0 && alpha(38,3)==0,"Paint outside rounded panes");
            UI.Motion=true;
            wrapper.Transition(false);
            WaitForAnimation(()=>wrapper.CacheMode==null && !IsWindowVisible(layer.Handle));
            wrapper.Transition(true);
            WaitForAnimation(()=>wrapper.CacheMode==null && IsWindowVisible(layer.Handle));
            w.Close();
            Require(layer.Handle==IntPtr.Zero,"Blur layer not released");
            UI.Motion=false;
            Console.WriteLine("Native blur layer, rounded clips, click-through, hide, restore and disposal passed");
        }

        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        // Sample a single line on our own opaque test card. Reading related
        // points in one frame avoids mixing pixels from different DWM updates.
        static int[] TestRow(Window card,Window front,FrostLayer layer,int x,int y,int width)
        {
            var allowed=new System.Windows.Interop.WindowInteropHelper(card).Handle;
            var overlay=new System.Windows.Interop.WindowInteropHelper(front).Handle;
            var origin=card.PointToScreen(new Point(x,y));
            var end=card.PointToScreen(new Point(x+width,y));
            int sx=(int)Math.Round(origin.X),sy=(int)Math.Round(origin.Y);
            int n=(int)Math.Round(end.X)-sx;
            for(int i=0;i<n;i++) {
                var top=WindowFromPoint(new System.Drawing.Point(sx+i,sy));
                Require(top==allowed || top==overlay || top==layer.Handle,"Test card was obscured");
            }
            using(var row=new System.Drawing.Bitmap(n,1)) {
                using(var g=System.Drawing.Graphics.FromImage(row)) g.CopyFromScreen(sx,sy,0,0,row.Size);
                return Enumerable.Range(0,n).Select(i=>(int)row.GetPixel(i,0).R).ToArray();
            }
        }
        static int Contrast(int[] values) {return values.Max()-values.Min();}

        // Fine stripes on the left, a single black/white edge on the right.
        // The default should diffuse the former but preserve the larger shapes.
        static void StripeCheck()
        {
            var area=SystemParameters.WorkArea;
            var card=new Window {Left=area.Right-340,Top=area.Bottom-150,Width=300,Height=78,
                ShowActivated=false,Topmost=true,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
                ResizeMode=ResizeMode.NoResize,Background=Brushes.White};
            var stripes=new Canvas();
            for(int x=0;x<300;x+=4) {
                var black=new Border {Width=2,Height=78,Background=Brushes.Black,SnapsToDevicePixels=true};
                Canvas.SetLeft(black,x);
                stripes.Children.Add(black);
            }
            var dark=new Border {Width=140,Height=78,Background=Brushes.Black};
            var light=new Border {Width=70,Height=78,Background=Brushes.White};
            Canvas.SetLeft(dark,145);Canvas.SetLeft(light,215);
            stripes.Children.Add(dark);stripes.Children.Add(light);
            card.Content=stripes;
            var front=new Window {Left=card.Left,Top=card.Top,Width=300,Height=78,ShowActivated=false,
                Topmost=true,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                AllowsTransparency=true,Background=Brushes.Transparent};
            var wrapper=new RevealMotion(0.96,48,true);
            var a=new GlassSurface(false,false){Width=132,Height=54,Margin=new Thickness(4,0,4,0)};
            var b=new GlassSurface(false,true){Width=132,Height=54,Margin=new Thickness(4,0,4,0)};
            wrapper.Child=UI.Row(a,b);
            front.Content=wrapper;
            var layer=new FrostLayer(front,wrapper);
            layer.SetPanes(a,b);
            try {
                card.Show();
                front.Show();
                var watch=System.Diagnostics.Stopwatch.StartNew();
                WaitForAnimation(()=>watch.ElapsedMilliseconds>420 && IsWindowVisible(layer.Handle));
                DwmFlush();
                Func<int,int,int,int[]> sample=(x,y,width)=>TestRow(card,front,layer,x,y,width);
                int fine=Contrast(sample(60,39,12));
                int[] edge=sample(178,39,74);
                int jump=edge.Zip(edge.Skip(1),(l,r)=>Math.Abs(l-r)).Max();
                Console.WriteLine("Fine detail {0}, broad edge {1}, biggest step {2}",fine,Contrast(edge),jump);
                Require(fine<18 && jump<16,"Sharp detail leaked into the frosted bars");
                Require(Contrast(edge)>90,"Frosted material obscured large shapes");
                Require(Contrast(sample(138,39,4))>195 && Contrast(sample(6,15,4))>195 &&
                        Contrast(sample(60,6,4))>195,"Blur outside the bars");
                // A pre-blurred host source makes the first nonzero value look
                // like a ~30px blur. Check fractional steps and the edge slope.
                int previousJump=Int32.MaxValue;
                foreach(float sigma in new[]{0f,0.5f,0.6f,1f,2f,4f,(float)Profile.MaxSigma}) {
                    Profile.BlurSigma=sigma;
                    layer.RefreshBlur();
                    watch.Restart();
                    WaitForAnimation(()=>watch.ElapsedMilliseconds>165);
                    DwmFlush();
                    int contrast=Contrast(sample(60,39,12));
                    var ramp=sample(178,39,74);
                    int slope=ramp.Zip(ramp.Skip(1),(l,r)=>Math.Abs(l-r)).Max();
                    Console.WriteLine("Gaussian {0}px: fine {1}, broad {2}, biggest step {3}",sigma,contrast,Contrast(ramp),slope);
                    Require(slope<previousJump,"Increasing sigma did not soften the edge");
                    previousJump=slope;
                    if(sigma==0) Require(contrast>185,"Zero must leave fine detail sharp");
                    if(sigma==1) Require(slope>50 && slope<115 && Contrast(ramp)>180,"1px has an extra blur");
                    if(sigma==Profile.MaxSigma)
                        Require(Contrast(edge)>Contrast(ramp)+20,"Maximum sigma did not soften the broad edge");
                    Require(Contrast(sample(138,39,4))>195 && Contrast(sample(6,15,4))>195,"Gaussian blur outside bars");
                }
            } finally {front.Close();card.Close();}
        }

        static void TaskbarChecks()
        {
            var controller=new Taskbar();
            var primary=(IntPtr)1;
            var secondary=(IntPtr)2;
            var recreated=(IntPtr)3;
            var other=(IntPtr)4;
            var bars=new Dictionary<IntPtr,bool>{{primary,true},{secondary,true},{other,false}};
            int changes=0;
            Action<bool> sync=hide=>controller.Sync(hide,bars.Keys,h=>bars[h],(h,visible)=>{
                changes++;bars[h]=visible;return true;
            });
            sync(false);
            Require(changes==0,"Taskbar touched on startup");
            sync(true);sync(true);
            Require(changes==2 && !bars.Values.Any(v=>v),"Repeated hide or visible taskbar");
            bars[primary]=true;
            sync(true);
            Require(changes==3 && !bars[primary],"Visible taskbar not hidden again");
            bars.Remove(secondary);bars[recreated]=true;
            sync(true);
            Require(!bars[recreated],"Recreated taskbar left visible");
            controller.Sync(false,new IntPtr[0],h=>false,(h,v)=>{throw new Exception("Unexpected taskbar call");});
            sync(false);sync(false);
            Require(changes==6 && bars[primary] && bars[recreated] && !bars[other],"Unexpected restore");
            controller.Sync(true,bars.Keys,h=>bars[h],(h,v)=>false);
            sync(false);
            Require(changes==6,"Restored failed hide");
            var pending=new List<bool>();
            foreach(bool hide in new[]{true,false})
                controller.Sync(hide,new[]{primary},h=>true,(h,v)=>{pending.Add(v);return true;});
            Require(pending.SequenceEqual(new[]{false,true}),"Unbalanced requests on immediate exit");
            Console.WriteLine("Taskbar lifecycle passed");
        }

        static void Save(FrameworkElement el,string name,int w=0,int h=0)
        {
            el.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            if(w==0) w=(int)Math.Ceiling(el.DesiredSize.Width);
            if(h==0) h=(int)Math.Ceiling(el.DesiredSize.Height);
            el.Arrange(new Rect(0,0,w,h));el.UpdateLayout();
            var target=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            target.Render(el);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
            using(var stream=File.Create(Path.Combine("out",name+".png")))encoder.Save(stream);
            Console.WriteLine("{0}: {1} x {2}",name,w,h);
        }

        static void WaitForAnimation(Func<bool> condition,int timeout=2500)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Render) {Interval=TimeSpan.FromMilliseconds(8)};
            var limit=System.Diagnostics.Stopwatch.StartNew();
            timer.Tick+=delegate {
                if(condition() || limit.ElapsedMilliseconds>timeout) frame.Continue=false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            Require(condition(),"Timed out waiting for WPF update");
        }

        void CheckAppScroll(List<LaunchItem> catalog)
        {
            var previous=apps;
            apps=catalog;
            var panel=new PopupWindow("apps") {Left=-14000,Top=-14000,ShowActivated=false,Topmost=false};
            var body=(Grid)Applications();
            var list=(ListBox)((Grid)body.Children[1]).Children[0];
            panel.SetBody(UI.Glass(body,true),area);
            panel.Width=496;
            panel.Transition(true);
            panel.Show();
            WaitForAnimation(()=>list.ItemContainerGenerator.ContainerFromIndex(0)!=null);
            int n=list.Items.Count;
            int realized=Enumerable.Range(0,n).Count(i=>list.ItemContainerGenerator.ContainerFromIndex(i)!=null);
            Require(n<=20 || realized<20,"App rows not virtualized");
            list.ScrollIntoView(list.Items[n-1]);
            WaitForAnimation(()=>list.ItemContainerGenerator.ContainerFromIndex(n-1)!=null);
            var last=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(n-1);
            var button=(Button)((Grid)last.Content).Children[0];
            Require(System.Windows.Automation.AutomationProperties.GetName(button)==((LaunchItem)list.Items[n-1]).Title,
                "Recycled row shows wrong app");
            panel.Close();
            apps=previous;query=null;
            Console.WriteLine("App scrolling passed, {0} of {1} rows realized initially",realized,n);
        }

        static void ClickBarButton(Button button,Action afterPress=null)
        {
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left) {
                RoutedEvent=Mouse.PreviewMouseDownEvent
            });
            if(afterPress!=null) afterPress();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left) {
                RoutedEvent=Mouse.MouseUpEvent, Handled=true
            });
        }

        void DockButtonChecks(Func<int> desktopClicks)
        {
            area=new Rect(-15000,-15000,1920,1080);
            BuildBar();
            var appsIsland=islands.Children.OfType<GlassSurface>().Single(g=>(string)g.Tag=="apps");
            var buttons=(StackPanel)appsIsland.Child;
            var start=(Button)buttons.Children[0];
            var last=(GlassSurface)islands.Children[islands.Children.Count-1];
            var desktop=(Button)last.Child;
            Require((string)last.Tag=="desktop" && !start.Focusable && !desktop.Focusable,"Dock can steal popup focus");
            foreach(bool animate in new[]{false,true}) {
                UI.Motion=animate;
                ClickBarButton(start);
                Require(page=="apps" && query!=null && query.Focusable && appsIsland.Active,"First press did not open Start");
                ClickBarButton(start);
                Require(page==null && flyout==null && !appsIsland.Active,"Second press reopened Start");
                ClickBarButton(start);
                var menu=flyout;
                menu.ShowActivated=false;menu.Topmost=false;menu.Show();
                WaitForAnimation(()=>((Decorator)menu.Content).CacheMode==null);
                // Reproduce popup deactivation between the press and release.
                ClickBarButton(start,delegate {
                    Require(pageAtPress=="apps","Lost the pressed popup");
                    Dismiss();
                });
                Require(page==null && flyout==null,"Dismissed Start reopened on release");
                ClickBarButton(start);
                Require(page=="apps","New press ignored while closing");
                int before=desktopClicks();
                ClickBarButton(desktop);
                Require(desktopClicks()==before+1 && page==null,"Desktop action did not dismiss the popup");
                ClickBarButton(desktop);
                Require(desktopClicks()==before+2,"Second desktop action missed");
                WaitForAnimation(()=>outgoing==null);
            }
            UI.Motion=false;
            Console.WriteLine("Start toggle, focus loss during press and desktop button passed with motion on/off");
        }

        void MotionChecks()
        {
            UI.Motion=true;
            foreach(bool atTop in new[]{false,true}) {
                Profile.AtTop=atTop;
                var panel=new PopupWindow("home") {
                    Left=-14000,Top=-14000,ShowActivated=false,Topmost=false
                };
                panel.SetBody(PageContent("home"),area);
                panel.Anchor(panel.Left+panel.Width/2);
                var root=(Decorator)panel.Content;
                var transforms=((TransformGroup)root.RenderTransform).Children;
                var zoom=(ScaleTransform)transforms[0];
                var offset=(TranslateTransform)transforms[1];
                Require(root.Opacity==0 && zoom.ScaleX<1 && (atTop?offset.Y<0:offset.Y>0),"Incorrect starting pose");
                panel.Show();
                panel.Transition(true);
                WaitForAnimation(()=>root.CacheMode==null && root.Opacity==1);
                Require(zoom.ScaleX==1 && zoom.ScaleY==1 && offset.Y==0 && !root.HasAnimatedProperties,"Popup did not settle");
                bool stale=false;
                panel.Transition(false,()=>stale=true);
                WaitForAnimation(()=>root.Opacity<0.98);
                Require(!panel.IsHitTestVisible && root.Opacity>0,"No intermediate frame on close");
                double before=root.Opacity;
                panel.Transition(true);
                Require(Math.Abs(root.Opacity-before)<0.001,"Reversing opacity jumped");
                WaitForAnimation(()=>root.CacheMode==null && root.Opacity==1);
                Require(panel.IsHitTestVisible && !stale,"Stale callback closed the reopened popup");
                panel.Transition(false);
                WaitForAnimation(()=>root.CacheMode==null && root.Opacity==0);
                UI.Motion=false;
                panel.Transition(true);
                Require(root.Opacity==1 && root.CacheMode==null,"Reduced motion failed");
                panel.Close();
                UI.Motion=true;
            }
            Profile.AtTop=false;
            Console.WriteLine("Popup open, reverse, dismiss and reduced motion passed at both edges");

            // Show real layered windows outside the desktop, without taking focus.
            area=new Rect(-15000,-15000,1920,1080);
            BuildBar();
            ShowPage("home");
            var first=flyout;
            first.ShowActivated=false;first.Topmost=false;first.Show();
            WaitForAnimation(()=>((Decorator)first.Content).CacheMode==null);
            ShowPage("home");
            Require(flyout==first && ((Decorator)first.Content).CacheMode==null,"Refresh replayed motion");
            ShowPage("system");
            var second=flyout;
            second.ShowActivated=false;second.Topmost=false;second.Show();
            Require(outgoing==first && !first.IsHitTestVisible,"Old popup still handles input");
            ShowPage("home");
            Require(flyout==first && first.IsHitTestVisible,"Quick switch did not reverse");
            WaitForAnimation(()=>outgoing==null && ((Decorator)first.Content).CacheMode==null);
            Require(!second.IsVisible && first.IsVisible,"Wrong popup survived");
            Dismiss();
            WaitForAnimation(()=>outgoing==null);
            Require(!first.IsVisible && flyout==null && page==null,"Popup was not closed");
            Fold();
            Reveal();
            WaitForAnimation(()=>barSurface.CacheMode==null);
            Require(!folded && !folding && barSurface.Opacity==1,"Dock reversal failed");
            Fold();
            WaitForAnimation(()=>folded);
            Require(Height==6 && Width==112,"Dock didn't settle into the hint");
            Reveal();
            WaitForAnimation(()=>barSurface.CacheMode==null);
            Require(Content==barSurface && barSurface.Opacity==1 && !folded,"Dock failed to reopen");
            UI.Motion=false;
            Console.WriteLine("Rapid popup switching and dock folding passed");
        }
        void RunChecks()
        {
            Require(BlurSteps.Take(21).SequenceEqual(Enumerable.Range(0,21).Select(i=>i/10f)) &&
                    BlurSteps.Last()==Profile.MaxSigma && BlurSteps.Zip(BlurSteps.Skip(1),(l,r)=>l<r).All(x=>x),
                    "Invalid fractional blur slider range");
            UI.Motion=false;
            Profile.AutoHide=true;
            Windows.ReadStats();
            var all=Library.Read();
            CheckGlassTint();
            Require(all.Count>0,"Windows app catalog empty");
            Console.WriteLine("Shell catalog {0}, icons {1}",all.Count,all.Count(a=>a.Icon!=null));
            var sample=all.Where(a=>new[]{"Calculator","Clock","File Explorer","Microsoft Edge","Notepad","Paint","Photos","Settings","Microsoft Store","Snipping Tool","Calendar","Microsoft Teams","Camera","Media Player","Maps","Weather","Windows Security","WordPad"}.Contains(a.Title)).ToList();
            Require(sample.Count>=4,"Sample app list too small for test");
            audio.Update();Console.WriteLine("Playback endpoint available: "+audio.Ready);
            var live=Windows.Tasks();
            Console.WriteLine("Windows {0}, icons {1}",live.Count,live.Count(t=>t.Icon!=null));
            foreach(var item in sample.Take(9)) tasks.Add(new TaskItem {Title=item.Title,Handle=(IntPtr)(tasks.Count+1),Icon=item.Icon});
            lastFocus=(IntPtr)2;
            Windows.ReadStats();Clock();
            typingHint=VietnameseOn;
            SetApps(sample);
            BuildBar();
            cpuRing.Value=31;ramRing.Value=62;cpu.Text="31%";ram.Text="62%";
            Save(islands,"bar",(int)Width,(int)Height);
            SaveIslandDemo();
            Profile.AtTop=true;Profile.HideTaskbar=true;
            foreach(string kind in new[]{"home","quick","system","apps","tasks"}) Save(PageContent(kind),kind);
            Profile.VioletGlass=false;
            RefreshGlass();
            Save(islands,"bar-frost",(int)Width,(int)Height);
            if(UI.Transparency) Require(!File.ReadAllBytes("out/bar.png").SequenceEqual(File.ReadAllBytes("out/bar-frost.png")),
                "Switching the glass did not repaint the dock");
            foreach(string kind in new[]{"home","quick","apps"}) Save(PageContent(kind),kind+"-frost");
            Profile.VioletGlass=true;
            RefreshGlass();
            Profile.AtTop=false;Profile.HideTaskbar=false;
            var search=PageContent("apps");
            query.Text="notepad";
            var appBody=(Grid)search.Child;
            var results=(ListBox)((Grid)appBody.Children[1]).Children[0];
            Require(results.Items.Count==1 && ((LaunchItem)results.SelectedItem).Title=="Notepad","Filtering failed");
            Save(search,"search");
            query.Text="no-such-app-name-ever";
            Require(results.Items.Count==0 && results.SelectedItem==null,"Empty state missing");
            query.Text="";
            Require(results.Items.Count==sample.Count,"App list failed to recover");
            CheckAppScroll(all);
            var elapsed=TimeSpan.Zero;
            var timer=new FocusTimer(()=>elapsed);
            timer.Toggle();elapsed=TimeSpan.FromMinutes(25);
            Require(timer.Advance() && timer.Finished && timer.Remaining==TimeSpan.Zero,"Timer did not finish");
            foreach(double w in new[]{640,800,850,1024,1280,1920}){
                area=new Rect(0,0,w,700);
                BuildBar();
                Console.WriteLine("Monitor {0}: needed {1}, available {2}",w,islands.DesiredSize.Width,Width);
                Require(Width>=islands.DesiredSize.Width,"Bar clipped");
            }
            // Exercise the same reveal and fold layout used by the running dock.
            folded=true;Content=UI.Box(null);Reveal();
            Require(!folded && islands.IsVisible==IsVisible,"Reveal failed");
            // Exercise panel sizing off screen.
            UI.ReadTransparencySetting();
            CheckFrost();
            area=SystemParameters.WorkArea;
            BuildBar();
            foreach(var id in new[]{"quick","apps","tasks","home","system"}) {
                ShowPage(id);
                Require(flyout.Left>=area.Left && flyout.Top>=area.Top &&
                        flyout.Left+flyout.Width<=area.Right+1 && flyout.Top+flyout.Height<=area.Bottom+1, "Panel offscreen: "+id);
                flyout.Measure(new Size(flyout.Width,flyout.Height));
                flyout.Arrange(new Rect(0,0,flyout.Width,flyout.Height));
                flyout.UpdateLayout();
            }
            Dismiss();
            MotionChecks();
        }
        [STAThread]
        static int Main(string[] args)
        {
            try {
                if(args.Contains("--benchmark")) {Baseline(args.Contains("--native"));return 0;}
                if(args.Contains("--sensors")) {LiveSensors(args.Contains("--ping"));return 0;}
                if(args.Contains("--discord-status")) return DiscordStatus();
                if(args.Contains("--taskbar-status")) {
                    var bars=Windows.Taskbars().ToList();
                    Console.WriteLine("Explorer taskbars: {0}, visible: {1}",bars.Count,bars.Count(Windows.TaskbarVisible));
                    return bars.Count>0?0:1;
                }
                if(args.Contains("--glass-status")) {
                    Profile.Read();
                    Console.WriteLine("Saved Gaussian sigma: {0} px",Profile.BlurSigma);
                    int count=0;
                    IntPtr h=IntPtr.Zero;
                    while((h=FindWindowEx(IntPtr.Zero,h,null,"ReWindow frost"))!=IntPtr.Zero) {
                        if(!IsWindowVisible(h)) continue;
                        if((GetWindowLong(h,-20)&0x08080020)==0x08080020) count++;
                    }
                    Console.WriteLine("Visible click-through ReWindow frost hosts: "+count);
                    return count>0?0:1;
                }
                TaskbarChecks();
                var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
                UI.LoadStyles(app);
                if(args.Contains("--typing")) {TypingChecks(false);return 0;}
                if(args.Contains("--island")) {IslandChecks();return 0;}
                if(args.Contains("--detect-status")) {DetectionStatus();return 0;}
                if(args.Contains("--detection")) {DetectionChecks();return 0;}
                if(args.Contains("--discord")) {DiscordChecks();return 0;}
                if(args.Contains("--game-stats")) {GameStatsChecks();return 0;}
                if(args.Contains("--minimized")) {MinimizedChecks();return 0;}
                if(args.Contains("--bar-status")) return BarStatus();
                if(args.Contains("--recovery")) {RecoveryChecks();return 0;}
                if(args.Contains("--media-status")) {LiveSession();return 0;}
                if(args.Contains("--typing-live")) {TypingChecks(true);return 0;}
                if(args.Contains("--stripes")) {StripeCheck();return 0;}
                if(args.Contains("--behavior")) {BehaviorChecks();return 0;}
                if(args.Contains("--layout")) {GeometryChecks(true);return 0;}
                if(args.Contains("--dpi")) {DpiChecks();return 0;}
                if(args.Contains("--stress")) {StressChecks();return 0;}
                if(args.Contains("--catalog")) {CatalogChecks();return 0;}
                if(args.Contains("--host")) {HostChecks();return 0;}
                int desktopClicks=0;
                var dock=new Dock(()=>desktopClicks++);
                dock.RunChecks();
                dock.DockButtonChecks(()=>desktopClicks);
                dock.Close();
                BehaviorChecks();
                IslandChecks();
                DetectionChecks();
                DiscordChecks();
                GameStatsChecks();
                MinimizedChecks();
                TypingChecks(false);
                GeometryChecks(false);
                Console.WriteLine("Passed");
                return 0;
            } catch(Exception error) { Console.Error.WriteLine(error.ToString());return 1; }
        }
    }
}
