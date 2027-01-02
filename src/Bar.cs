using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        const int IconPitch=43;
        readonly List<TaskButton> taskButtons=new List<TaskButton>();
        LaunchItem[] shownPins;
        Button moreWindows,minimizedButton;
        TextBlock moreCount,minimizedCount;
        Border minimizedBadge;
        Rect builtArea;
        int barTaskCount;

        // Keep the same elements and focus targets when just the window title,
        // active window, or overflow count changes.
        sealed class TaskButton
        {
            readonly Border light=UI.Box(null,UI.Faint,15);
            readonly Border dot=UI.Box(null,UI.Clear,2);
            readonly Grid face;
            ImageSource picture;
            TaskItem target;
            bool selected;
            public readonly Button Control;

            public TaskButton(Dock dock)
            {
                dot.Height=3;
                dot.VerticalAlignment=VerticalAlignment.Bottom;
                dot.Margin=new Thickness(0,0,0,1);
                face=UI.Layer(light,dot);
                Control=UI.Button(face,"",()=>dock.Open(()=>Windows.Switch(target,true)),IconPitch,42,UI.Clear,15,true);
                ToolTipService.SetInitialShowDelay(Control,560);
            }
            public void Bind(TaskItem item,bool hot)
            {
                if(target==null || picture!=item.Icon) {
                    var icon=UI.Icon(item.Icon,25);
                    icon.Margin=new Thickness(0,0,0,3);
                    if(face.Children.Count==3) face.Children.RemoveAt(2);
                    face.Children.Add(icon);
                    picture=item.Icon;
                }
                if((string)Control.ToolTip!=item.Title) {
                    Control.ToolTip=item.Title;
                    AutomationProperties.SetName(Control,item.Title);
                }
                if(target==null || selected!=hot) {
                    light.Opacity=hot?1:0;
                    dot.Width=hot?14:4;
                    dot.Background=UI.Brush(hot?UI.Lilac:"#A79BBF");
                    selected=hot;
                }
                target=item;
            }
        }

        void BindTaskButtons()
        {
            UpdateMinimizedCount();
            int slots=taskButtons.Count;
            if(slots==0) return;
            // When the focused window is in the overflow, reserve the last
            // slot for it so the active indicator is always visible.
            int hot=tasks.FindIndex(t=>t.Handle==lastFocus);
            for(int i=0;i<slots;i++) {
                int j=hot>=slots && i==slots-1?hot:i;
                taskButtons[i].Bind(tasks[j],j==hot);
            }
            int extra=tasks.Count-slots;
            if(moreWindows!=null) {
                moreCount.Text="+"+extra;
                moreWindows.ToolTip=extra+" more windows";
            }
        }

        void AddGlass(FrameworkElement child,string target)
        {
            var group=UI.Glass(child,false,target=="home");
            group.Tag=target;
            islands.Children.Add(group);
        }

        void HighlightPanel()
        {
            string active=page;
            if(active=="minimized") active="apps";
            if(active=="tasks" && taskButtons.Count==0) active="apps";
            if(active=="system" && !hasMeters) active="quick";
            if(active=="discord") active="quick";
            foreach(GlassSurface pane in islands.Children) pane.Active=(string)pane.Tag==active;
        }

        bool hasMeters;
        void AddMeters(bool condensed)
        {
            cpu.Width=40;ram.Width=40;
            var usage=condensed
                ?UI.Row(UI.Space(4),cpuRing,UI.Space(6),ramRing,UI.Space(4))
                :UI.Row(UI.Space(5),cpuRing,UI.Space(5),UI.Col(UI.Text("CPU",10,UI.Dim,true),cpu),
                    UI.Space(4),ramRing,UI.Space(5),UI.Col(UI.Text("RAM",10,UI.Dim,true),ram),UI.Space(3));
            AddGlass(UI.Button(usage,"Processor and memory",()=>Toggle("system"),Double.NaN,42,UI.Clear,22),"system");
        }

        void UpdateMinimizedCount()
        {
            int count=tasks.Count(t=>t.Minimized);
            minimizedCount.Text=count>99?"99+":count.ToString();
            minimizedCount.FontSize=count>99?9:10;
            minimizedBadge.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
            string label="Minimized windows · "+count;
            minimizedButton.ToolTip=label;
            AutomationProperties.SetName(minimizedButton,label);
        }

        Button MinimizedButton(double width)
        {
            var icon=new System.Windows.Shapes.Path {
                Data=Geometry.Parse("M 3,1 H 17 Q 19,1 19,3 V 14 Q 19,16 17,16 H 3 Q 1,16 1,14 V 3 Q 1,1 3,1 Z M 6,7 L 10,11 14,7"),
                Stroke=UI.Brush(UI.Ink),StrokeThickness=1.65,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                Width=21,Height=18,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center
            };
            minimizedCount=UI.Text("",10,"#221334",true);
            minimizedCount.TextAlignment=TextAlignment.Center;
            minimizedBadge=UI.Box(minimizedCount,UI.Lilac,8);
            minimizedBadge.Padding=new Thickness(3,0,3,0);
            minimizedBadge.MinWidth=16;minimizedBadge.Height=16;
            minimizedBadge.HorizontalAlignment=HorizontalAlignment.Right;
            minimizedBadge.VerticalAlignment=VerticalAlignment.Top;
            minimizedBadge.Margin=new Thickness(0,1,0,0);
            minimizedButton=UI.Button(UI.Layer(icon,minimizedBadge),"Minimized windows",
                ()=>Toggle("minimized"),width,42,UI.Clear,18);
            UpdateMinimizedCount();
            return minimizedButton;
        }

        void AddLaunchers(int count,double buttonWidth)
        {
            var start=UI.Button(UI.Logo(),"Start · Find an app",()=>Toggle("apps"),buttonWidth+2,42,UI.Clear,20,true);
            var left=UI.Row(start);
            foreach(var pin in pins.Take(count)) left.Children.Add(PinButton(pin,count));
            if(count>0) left.Children.Add(UI.Split());
            left.Children.Add(UI.Button(UI.Glyph("\uE7C4",20),"Open windows",()=>Toggle("tasks"),buttonWidth,42,UI.Clear,18,true));
            left.Children.Add(MinimizedButton(buttonWidth));
            AddGlass(left,"apps");
        }

        void AddRunning(int count)
        {
            if(count==0) return;
            var row=UI.Row();
            for(int i=0;i<count;i++) {
                var slot=new TaskButton(this);
                taskButtons.Add(slot);
                row.Children.Add(slot.Control);
            }
            if(tasks.Count>count) {
                moreCount=UI.Text("",12,UI.Dim,true);
                moreCount.TextAlignment=TextAlignment.Center;
                moreWindows=UI.Button(moreCount,"All windows",()=>Toggle("tasks"),36,40,UI.Clear,15);
                row.Children.Add(moreWindows);
            }
            AddGlass(row,"tasks");
            BindTaskButtons();
        }

        void AddStatus(bool compact,double buttonWidth,int typingWidth)
        {
            var audio=compact?UI.Row(sound):UI.Row(UI.Space(10),net,UI.Space(12),sound,UI.Space(11),UI.Glyph("\uE70E",11,UI.Dim),UI.Space(10));
            audio.HorizontalAlignment=HorizontalAlignment.Center;
            var quick=UI.Button(audio,"Quick settings · Scroll for volume",()=>Toggle("quick"),compact?buttonWidth:88,42,UI.Clear,22);
            quick.PreviewMouseWheel+=delegate(object sender,System.Windows.Input.MouseWheelEventArgs e) {
                AdjustVolume(Math.Sign(e.Delta)*2);
                e.Handled=true;
            };
            if(typingWidth>0)
                AddGlass(UI.Row(TypingButton(typingWidth),UI.Split(),quick),"quick");
            else {
                typingButton=null;typingBadge=null;typingLabel=null;
                AddGlass(quick,"quick");
            }
            AddGlass(UI.Button(UI.Glyph("\uE80F",20,UI.Lilac),"Return to desktop · Click again to restore windows",
                ()=>Open(toggleDesktop),buttonWidth,42,UI.Clear,20,true),"desktop");
        }

        internal void BuildBar()
        {
            int taskCount=Math.Min(tasks.Count,7);
            if(shownPins!=null && builtArea==area && barTaskCount==taskCount &&
               builtTyping==(typingHint!=null) && pins.SequenceEqual(shownPins)) {
                BindTaskButtons();
                return;
            }
            builtArea=area;barTaskCount=taskCount;shownPins=pins.ToArray();
            builtTyping=typingHint!=null;
            taskButtons.Clear();moreWindows=null;moreCount=null;
            islands.Children.Clear();
            islands.LayoutTransform=Transform.Identity;
            foreach(FrameworkElement el in new FrameworkElement[]{cpu,ram,cpuRing,ramRing,net,sound}) {
                var old=el.Parent as Panel;
                if(old!=null) old.Children.Remove(el);
            }

            // A pane adds 22 DIPs for the rim, padding and side gaps. Reserve
            // space for all five primary actions before assigning icon slots.
            const int frame=22;
            int typingWidth=builtTyping?(area.Width<400?34:38):0;
            int typingSpace=typingWidth>0?typingWidth+11:0;
            bool compact=area.Width-typingSpace<488, narrow=area.Width-typingSpace<385;
            int padding=compact?12:24;
            int buttonWidth=narrow?34:40;
            int baseWidth=4*frame+(3*buttonWidth+2)+(compact?(narrow?62:76):122)+(compact?buttonWidth:88)+buttonWidth;
            int free=Math.Max(0,(int)area.Width-padding-baseWidth-typingSpace);
            // Reserve a live window before the performance labels. On narrow
            // screens, keep up to four pinned launchers and the switcher first.
            int reserve=tasks.Count==0?0:frame+IconPitch+(tasks.Count>1?36:0);
            if(free<reserve+Math.Min(4,pins.Count)*IconPitch+(pins.Count>0?11:0)) reserve=0;
            int count=Math.Min(pins.Count,Math.Max(0,(free-reserve-11)/IconPitch));
            if(count!=0) free-=11+count*IconPitch;
            int meterWidth=area.Width<882?0:free-reserve>=184?184:free-reserve>=96?96:0;
            hasMeters=meterWidth>0;
            free-=meterWidth;
            int slots=Math.Min(Math.Min(tasks.Count,6),Math.Max(0,(free-frame)/IconPitch));
            if(slots<tasks.Count) slots=Math.Min(slots,Math.Max(0,(free-frame-36)/IconPitch));

            if(hasMeters) AddMeters(meterWidth==96);
            AddLaunchers(count,buttonWidth);
            AddIsland(compact?(narrow?62:76):122);
            AddRunning(slots);
            AddStatus(compact,buttonWidth,typingWidth);
            if(area.Width-padding<baseWidth+typingSpace) {
                // Compress empty margins first so even the narrowest screens
                // keep a usable click target for each action and V/E.
                foreach(GlassSurface group in islands.Children) if(group!=capsule) {
                    group.Margin=new Thickness(2,0,2,0);
                    group.Padding=new Thickness(2,4,2,4);
                }
            }
            HighlightPanel();
            var infinite=new Size(Double.PositiveInfinity,Double.PositiveInfinity);
            islands.Measure(infinite);
            if(islands.DesiredSize.Width>area.Width-padding) {
                // Fractional DPI rounding can add a few pixels across the row.
                double k=Math.Max(1,area.Width-padding)/islands.DesiredSize.Width;
                islands.LayoutTransform=new ScaleTransform(k,k);
                islands.Measure(infinite);
            }
            SizeIsland(padding);
            Place();
        }
    }
}
