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
        Button moreWindows;
        TextBlock moreCount;
        Rect builtArea;
        int barTaskCount;
        bool shortClock;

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
            if(active=="tasks" && taskButtons.Count==0) active="apps";
            if(active=="system" && !hasMeters) active="quick";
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

        void AddLaunchers(int count,double buttonWidth)
        {
            var start=UI.Button(UI.Logo(),"Start · Find an app",()=>Toggle("apps"),buttonWidth+2,42,UI.Clear,20,true);
            var left=UI.Row(start);
            foreach(var pin in pins.Take(count)) left.Children.Add(PinButton(pin,count));
            if(count>0) left.Children.Add(UI.Split());
            left.Children.Add(UI.Button(UI.Glyph("\uE7C4",20),"Open windows",()=>Toggle("tasks"),buttonWidth,42,UI.Clear,18,true));
            AddGlass(left,"apps");
        }

        void AddClock(bool compact,bool narrow)
        {
            shortClock=compact;
            UpdateClockText(DateTime.Now);
            var text=UI.Col(time,date);
            time.TextAlignment=date.TextAlignment=compact?TextAlignment.Center:TextAlignment.Left;
            var home=compact?text:UI.Row(UI.Space(9),dial,UI.Space(10),text,UI.Space(8));
            home.HorizontalAlignment=HorizontalAlignment.Center;
            AddGlass(UI.Button(home,"Home · Calendar and focus timer",()=>Toggle("home"),
                compact?(narrow?62:76):122,42,UI.Clear,24),"home");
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
            foreach(FrameworkElement el in new FrameworkElement[]{date,time,cpu,ram,cpuRing,ramRing,net,sound,dial}) {
                var old=el.Parent as Panel;
                if(old!=null) old.Children.Remove(el);
            }

            // A pane adds 22 DIPs for the rim, padding and side gaps. Reserve
            // space for all four primary actions before assigning icon slots.
            const int frame=22;
            int typingWidth=builtTyping?(area.Width<400?34:38):0;
            int typingSpace=typingWidth>0?typingWidth+11:0;
            bool compact=area.Width-typingSpace<448, narrow=area.Width-typingSpace<345;
            int padding=compact?12:24;
            int buttonWidth=narrow?34:40;
            int baseWidth=4*frame+(2*buttonWidth+2)+(compact?(narrow?62:76):122)+(compact?buttonWidth:88)+buttonWidth;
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
            AddClock(compact,narrow);
            AddRunning(slots);
            AddStatus(compact,buttonWidth,typingWidth);
            HighlightPanel();
            var infinite=new Size(Double.PositiveInfinity,Double.PositiveInfinity);
            islands.Measure(infinite);
            if(islands.DesiredSize.Width>area.Width-padding) {
                // Fractional DPI rounding can add a few pixels across the row.
                double k=Math.Max(1,area.Width-padding)/islands.DesiredSize.Width;
                islands.LayoutTransform=new ScaleTransform(k,k);
                islands.Measure(infinite);
            }
            if(!folded) Width=expandedWidth=Math.Min(area.Width,islands.DesiredSize.Width+padding);
            Place();
        }
    }
}
