using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace ReWindow
{
    internal sealed partial class Dock
    {
        Action refreshSwitcher;
        ListBox activeResults;

        TextBox Search(string prompt)
        {
            var input=new TextBox { Background=UI.Brush(UI.Clear),Foreground=UI.Brush(UI.Ink),CaretBrush=UI.Brush(UI.Lilac),
                SelectionBrush=UI.Brush("#8C5BE4"),Padding=new Thickness(0,0,0,1),VerticalContentAlignment=VerticalAlignment.Center,
                BorderThickness=new Thickness(0),FontSize=15,FontFamily=new FontFamily("Segoe UI"),Height=34,MaxLength=140 };
            AutomationProperties.SetName(input,prompt);
            return input;
        }

        FrameworkElement Field(TextBox input,string prompt)
        {
            var hint=UI.Text(prompt,14,UI.Dim);hint.IsHitTestVisible=false;
            var field=UI.Layer(hint,input);field.Margin=new Thickness(36,0,8,0);
            var icon=UI.Glyph("\uE721",16,UI.Lilac);icon.HorizontalAlignment=HorizontalAlignment.Left;icon.Margin=new Thickness(8,0,0,0);
            var box=UI.Box(UI.Layer(icon,field),"#47070218",18,5);
            box.BorderBrush=UI.Brush("#4EFFFFFF");box.BorderThickness=new Thickness(1);
            input.GotKeyboardFocus+=delegate {box.BorderBrush=UI.Brush("#C2DEC1FF");};
            input.LostKeyboardFocus+=delegate {box.BorderBrush=UI.Brush("#4EFFFFFF");};
            input.TextChanged+=delegate {hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Hidden;};
            return box;
        }

        sealed class Results<T>:ListBox where T:class
        {
            readonly Func<T,FrameworkElement> makeRow;
            // Keep a bounded set of detached rows for common filter/backspace
            // sequences. Never transfer a live visual or a click to a new item.
            readonly Dictionary<T,FrameworkElement> spare=new Dictionary<T,FrameworkElement>();

            public Results(Func<T,FrameworkElement> makeRow,TextBox input,Action<T> choose)
            {
                this.makeRow=makeRow;
                Style=(Style)Application.Current.FindResource("AppResults");
                input.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                    int n=Items.Count;
                    if(n==0 || e.Key==Key.ImeProcessed) return;
                    if(e.Key==Key.Down || e.Key==Key.Up || e.Key==Key.PageDown || e.Key==Key.PageUp) {
                        int step=e.Key==Key.Down?1:e.Key==Key.Up?-1:e.Key==Key.PageDown?5:-5;
                        SelectedIndex=Math.Abs(step)==1?(SelectedIndex+step+n)%n:Math.Max(0,Math.Min(n-1,SelectedIndex+step));
                        ScrollIntoView(SelectedItem);
                        e.Handled=true;
                    } else if(e.Key==Key.Enter && SelectedItem!=null) {
                        e.Handled=true;
                        choose((T)SelectedItem);
                    }
                };
            }

            protected override void PrepareContainerForItemOverride(DependencyObject element,object item)
            {
                base.PrepareContainerForItemOverride(element,item);
                var key=(T)item;
                FrameworkElement row;
                if(!spare.TryGetValue(key,out row) || row.Parent!=null || VisualTreeHelper.GetParent(row)!=null)
                    row=makeRow(key);
                spare.Remove(key);
                ((ListBoxItem)element).Content=row;
            }

            protected override void ClearContainerForItemOverride(DependencyObject element,object item)
            {
                var container=(ListBoxItem)element;
                var row=container.Content as FrameworkElement;
                container.Content=null;
                base.ClearContainerForItemOverride(element,item);
                if(row!=null && spare.Count<24) spare[(T)item]=row;
            }

            public void SetItems(List<T> next,bool preserve)
            {
                var current=ItemsSource as List<T>;
                bool changed=current==null || !current.SequenceEqual(next);
                if(preserve && !changed) return;
                var selected=preserve?SelectedItem as T:null;
                if(changed) ItemsSource=next;
                if(next.Count==0) return;
                SelectedItem=selected!=null && next.Contains(selected)?selected:next[0];
                if(!preserve && IsLoaded) ScrollIntoView(SelectedItem);
            }
        }

        FrameworkElement AppRow(LaunchItem app)
        {
            var label=UI.Text(app.Title);
            var row=UI.Flexible(UI.Row(UI.Space(10),AppIcon(app,26),UI.Space(13)),label);
            var launch=UI.Button(row,app.Title,()=>Open(app.Launch),Double.NaN,44);
            bool pinned=pins.Contains(app);
            var pin=UI.Button(UI.Glyph(pinned?"\uE77A":"\uE718",15,pinned?UI.Lilac:UI.Dim),
                pinned?"Unpin "+app.Title:"Pin "+app.Title,()=>Pin(app),40,40);
            if(!pinned && pins.Count>=8) {
                pin.IsEnabled=false;pin.Opacity=0.48;
                pin.ToolTip="All eight slots are full. Unpin an app to make room.";
                ToolTipService.SetShowOnDisabled(pin,true);
            }
            return UI.Between(launch,pin);
        }

        FrameworkElement TaskRow(TaskItem task)
        {
            var title=UI.Text("");
            title.SetBinding(TextBlock.TextProperty,new Binding("Title"){Source=task});
            var line=UI.Flexible(UI.Row(UI.Space(10),UI.Icon(task.Icon,28),UI.Space(14)),title,
                UI.Row(UI.Space(6),UI.Glyph("\uE8A7",14,UI.Dim),UI.Space(14)));
            var button=UI.Button(line,task.Title,()=>Open(()=>Windows.Switch(task,false)),Double.NaN,52);
            button.SetBinding(ToolTipProperty,new Binding("Title"){Source=task});
            button.SetBinding(AutomationProperties.NameProperty,new Binding("Title"){Source=task});
            button.Margin=new Thickness(0,2,0,2);
            return button;
        }

        static TextBlock EmptyResult()
        {
            var text=UI.Text("",14,UI.Dim);
            text.VerticalAlignment=VerticalAlignment.Top;
            text.Margin=new Thickness(10);
            text.IsHitTestVisible=false;
            return text;
        }
        FrameworkElement CompactSearchHeader(TextBox input,string prompt)
        {
            var header=UI.Between(Field(input,prompt),UI.Small("\uE711","Close",Dismiss));
            header.Margin=new Thickness(0,0,0,6);
            return header;
        }

        FrameworkElement Applications()
        {
            const string prompt="Search installed apps";
            var input=Search(prompt);query=input;
            bool showHint=PanelSpace>=196;
            var results=new Results<LaunchItem>(AppRow,input,item=>Open(item.Launch)) {
                Height=Math.Max(44,Math.Min(312,PanelSpace-(showHint?137:94)))
            };
            activeResults=results;
            var empty=EmptyResult();
            var count=UI.Text(loaded?apps.Count+" apps":"Loading…",12,UI.Dim);
            var header=PanelSpace<155?CompactSearchHeader(input,prompt):UI.Col(Heading("Start",count),Field(input,prompt),
                showHint?TitleLine("All apps",pins.Count==8?"8/8 pinned":"Pin to bar"):UI.Space(0,5));
            Action filter=delegate {
                string term=input.Text.Trim();
                var matches=apps.Where(a=>a.Title.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0)
                    .OrderByDescending(a=>a.Title.StartsWith(term,StringComparison.CurrentCultureIgnoreCase))
                    .ThenByDescending(a=>pins.Contains(a)).ToList();
                results.SetItems(matches,false);
                if(loaded) count.Text=matches.Count+(matches.Count==1?" app":" apps");
                empty.Text=matches.Count!=0?"":!loaded?"Loading Windows apps…":
                    apps.Count==0?"No items available from Windows.":"No matching apps.";
            };
            input.TextChanged+=delegate {filter();};
            filter();
            return UI.Sheet(header,UI.Layer(results,empty));
        }

        FrameworkElement Switcher()
        {
            const string prompt="Find an open window";
            var input=Search(prompt);query=input;
            var count=UI.Text("",12,UI.Dim);
            var results=new Results<TaskItem>(TaskRow,input,item=>Open(()=>Windows.Switch(item,false))) {
                Height=Math.Max(56,Math.Min(PanelSpace-104,Math.Max(68,Math.Min(336,tasks.Count*56))))
            };
            activeResults=results;
            var empty=EmptyResult();
            Action<bool> render=preserve=>{
                string term=input.Text.Trim();
                var matches=tasks.Where(t=>t.Title.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
                count.Text=term.Length==0?tasks.Count+" open":matches.Count+" of "+tasks.Count;
                empty.Text=matches.Count>0?"":tasks.Count==0?"No other windows are open.":"No matching windows.";
                results.SetItems(matches,preserve);
            };
            refreshSwitcher=()=>render(true);
            input.TextChanged+=delegate {render(false);};
            render(false);
            var header=PanelSpace<160?CompactSearchHeader(input,prompt):UI.Col(Heading("Windows",count),Field(input,prompt),UI.Space(0,10));
            return UI.Sheet(header,UI.Layer(results,empty));
        }
    }
}
