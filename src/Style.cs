using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ReWindow
{
    internal static class UI
    {
        public const string Ink="#FFFFFF", Dim="#F0EEF9", Lilac="#E4D6FF", Orchid="#F3BFFF", Faint="#1AFFFFFF", Clear="#00FFFFFF";
        static readonly Dictionary<string, SolidColorBrush> BrushesByName=new Dictionary<string,SolidColorBrush>();
        static readonly FontFamily Segoe=new FontFamily("Segoe UI");
        static readonly FontFamily Semibold=new FontFamily("Segoe UI Semibold");
        static readonly FontFamily Symbols=new FontFamily("Segoe MDL2 Assets");
        static readonly DropShadowEffect TextShadow=MakeTextShadow();
        static DropShadowEffect MakeTextShadow()
        {
            var effect=new DropShadowEffect {BlurRadius=2.6,ShadowDepth=0.45,Direction=270,
                Color=Color.FromRgb(3,4,17),Opacity=1};
            effect.Freeze();
            return effect;
        }
        public static bool Motion=SystemParameters.ClientAreaAnimation;
        static readonly ControlTemplate ButtonTemplate=MakeTemplate();
        internal static bool Transparency {
            get {return !SystemParameters.HighContrast && transparency;}
        }
        static bool transparency=true;

        public static void ReadTransparencySetting()
        {
            try {
                transparency=Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1))!=0;
            } catch(System.Security.SecurityException) { transparency=false; }
              catch(System.IO.IOException) { transparency=false; }
              catch(UnauthorizedAccessException) { transparency=false; }
        }

        public static void LoadStyles(Application app)
        {
            using(var stream=typeof(UI).Assembly.GetManifestResourceStream("Controls.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
        }

        static ControlTemplate MakeTemplate()
        {
            var p=new FrameworkElementFactory(typeof(ContentPresenter));
            p.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
            p.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Stretch);
            return new ControlTemplate(typeof(Button)) {VisualTree=p};
        }

        public static SolidColorBrush Brush(string hex)
        {
            SolidColorBrush result;
            if(!BrushesByName.TryGetValue(hex,out result)) {
                result=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                result.Freeze();
                BrushesByName.Add(hex,result);
            }
            return result;
        }
        public static StackPanel Row(params UIElement[] children) { return Stack(Orientation.Horizontal,children); }
        public static StackPanel Col(params UIElement[] children) { return Stack(Orientation.Vertical,children); }
        static StackPanel Stack(Orientation direction, params UIElement[] children)
        {
            var stack=new StackPanel { Orientation=direction, VerticalAlignment=VerticalAlignment.Center };
            foreach(var el in children) if(el!=null) stack.Children.Add(el);
            return stack;
        }
        public static Grid Layer(params UIElement[] elements)
        {
            var g=new Grid();
            foreach(var e in elements) g.Children.Add(e);
            return g;
        }
        public static TextBlock Text(string s, double size=14, string color=Ink, bool bold=false)
        {
            var foreground=Brush(color);
            return new TextBlock { Text=s, FontFamily=bold?Semibold:Segoe,FontSize=size, Foreground=foreground,
                Effect=Transparency && foreground.Color.G>144?TextShadow:null,
                TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center };
        }
        public static TextBlock Glyph(string code,double size=18,string color=Ink)
        {
            var t=Text(code,size,color); t.FontFamily=Symbols; t.HorizontalAlignment=HorizontalAlignment.Center;
            t.TextTrimming=TextTrimming.None;
            return t;
        }
        public static FrameworkElement Icon(ImageSource src,double size)
        {
            if(src==null) return Glyph("\uECAA",size*0.78,Lilac);
            var img=new Image { Source=src, Width=size, Height=size, Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center};
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
            return img;
        }
        public static FrameworkElement Space(double w,double h=0) {return new Border {Width=w,Height=h};}
        public static Border Box(UIElement child,string background=Faint, double radius=14, double padding=0)
        {
            return new Border { Child=child,CornerRadius=new CornerRadius(radius),Background=Brush(background),Padding=new Thickness(padding) };
        }
        public static GlassSurface Glass(UIElement child,bool panel=false,bool center=false)
        {
            var shell=new GlassSurface(panel,center) {Child=child};
            shell.Padding=panel?new Thickness(17,16,17,16):new Thickness(6,4,6,4);
            if(!panel) { shell.Height=54; shell.Margin=new Thickness(4,0,4,0); }
            return shell;
        }
        public static Border Inset(UIElement child,double radius,double padding,bool accent=false)
        {
            var b=Box(child,Clear,radius,Math.Max(0,padding-1));
            GlassSurface.Coat(b,accent);
            return b;
        }
        public static void Animate(DependencyObject target,DependencyProperty prop,double to,int ms=170,double? from=null)
        {
            var a=new DoubleAnimation { To=to, Duration=TimeSpan.FromMilliseconds(Motion?ms:0), EasingFunction=new CubicEase {EasingMode=EasingMode.EaseOut} };
            if(from.HasValue) a.From=from;
            ((IAnimatable)target).BeginAnimation(prop,a);
        }
        public static Button Button(FrameworkElement child,string name,Action action,double w=Double.NaN,double h=40,
                                    string background=Clear,double radius=13,bool magnify=false)
        {
            var b=Box(child,background,radius);
            if(background==Faint && h>=60) GlassSurface.Coat(b,false);
            var resting=b.Background;
            b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.VerticalAlignment=VerticalAlignment.Stretch;
            var btn=new Button { Template=ButtonTemplate,Width=w,Height=h,Background=Brush(Clear),Content=b,
                BorderThickness=new Thickness(0),Cursor=System.Windows.Input.Cursors.Hand };
            AutomationProperties.SetName(btn,name);
            if(!String.IsNullOrEmpty(name)) { btn.ToolTip=name; ToolTipService.SetInitialShowDelay(btn,560); }
            var scale=new ScaleTransform();
            child.RenderTransformOrigin=new Point(0.5,0.5); child.RenderTransform=scale;
            Action<double> zoom=delegate(double k) {
                if(!Motion) return;
                Animate(scale,ScaleTransform.ScaleXProperty,k,135);
                Animate(scale,ScaleTransform.ScaleYProperty,k,135);
            };
            Action<bool> highlight=delegate(bool on) {
                b.Background=on?Brush(background==Lilac?"#F0E5FF":"#527452B6"):resting;
                if(magnify) zoom(on?1.14:1);
            };
            btn.MouseEnter+=delegate{highlight(true);};
            btn.MouseLeave+=delegate{highlight(btn.IsKeyboardFocused);};
            btn.GotKeyboardFocus+=delegate{highlight(true);};
            btn.LostKeyboardFocus+=delegate{highlight(btn.IsMouseOver);};
            btn.PreviewMouseLeftButtonDown+=delegate { zoom(0.93); };
            btn.PreviewMouseLeftButtonUp+=delegate { zoom(magnify && btn.IsMouseOver?1.14:1); };
            btn.LostMouseCapture+=delegate {if(!btn.IsMouseOver) zoom(1);};
            btn.Click+=delegate { action(); };
            return btn;
        }
        public static Button Small(string icon,string name,Action action,double w=36,string bg=Clear)
        {
            return Button(Glyph(icon,16),name,action,w,36,bg,18);
        }
        public static FrameworkElement Split()
        {
            return new Border{Width=1,Height=23,Margin=new Thickness(5,0,5,0),Background=Brush("#30FFFFFF")};
        }
        public static Grid Between(FrameworkElement left,FrameworkElement right)
        {
            var g=new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            Grid.SetColumn(right,1);
            g.Children.Add(left);g.Children.Add(right);
            return g;
        }
        // Measure the outer controls first. The label or slider gets exactly
        // the space left between them, even with the vertical scrollbar shown.
        public static DockPanel Flexible(FrameworkElement before,FrameworkElement middle,FrameworkElement after=null)
        {
            var row=new DockPanel {VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(before,System.Windows.Controls.Dock.Left);
            row.Children.Add(before);
            if(after!=null) {
                DockPanel.SetDock(after,System.Windows.Controls.Dock.Right);
                row.Children.Add(after);
            }
            row.Children.Add(middle);
            return row;
        }
        public static Grid Sheet(FrameworkElement header,FrameworkElement body,FrameworkElement footer=null)
        {
            // Match the visual order when navigating by Tab. Only the middle
            // row gives up space when the work area is short.
            var frame=new Grid();
            frame.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            frame.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
            frame.Children.Add(header);
            Grid.SetRow(body,1);
            frame.Children.Add(body);
            if(footer!=null) {
                frame.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
                Grid.SetRow(footer,2);
                frame.Children.Add(footer);
            }
            System.Windows.Input.KeyboardNavigation.SetTabNavigation(frame,System.Windows.Input.KeyboardNavigationMode.Cycle);
            return frame;
        }
        public static FrameworkElement Logo()
        {
            var p=new UniformGrid{Columns=2,Rows=2,Width=23,Height=23,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            foreach(string c in new[]{"#E6CEFF","#C69BFF","#B580FF","#9454F2"})
                p.Children.Add(new Border{CornerRadius=new CornerRadius(1.4),Margin=new Thickness(0.85),Background=Brush(c)});
            return p;
        }
        public static ScrollViewer Scroll(FrameworkElement body,double max=Double.PositiveInfinity)
        {
            return new ScrollViewer { Content=body, MaxHeight=max, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, PanningMode=PanningMode.VerticalOnly,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Focusable=false };
        }
        public static ScrollViewer FindScroll(DependencyObject node)
        {
            if(node is ScrollViewer) return (ScrollViewer)node;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++) {
                var found=FindScroll(VisualTreeHelper.GetChild(node,i));
                if(found!=null) return found;
            }
            return null;
        }
    }

    internal sealed class Meter:FrameworkElement
    {
        readonly Pen track, fill;
        readonly string symbol, tint;
        int amount;
        public int Value { set { if(amount!=value) {amount=value; InvalidateVisual();} } }
        public Meter(string symbol,string tint)
        {
            this.symbol=symbol; this.tint=tint;
            Width=30;Height=30;
            track=new Pen(UI.Brush("#39C6AFEA"),2.4);
            fill=new Pen(UI.Brush(tint),2.4) {StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        }
        protected override void OnRender(DrawingContext c)
        {
            const double r=12.75;
            var center=new Point(15,15);
            c.DrawEllipse(null,track,center,r,r);
            if(amount>0) {
                double a=Math.Min(99.99,amount)*Math.PI/50;
                var g=new StreamGeometry();
                using(var ctx=g.Open()) {
                    ctx.BeginFigure(new Point(15,15-r),false,false);
                    ctx.ArcTo(new Point(15+r*Math.Sin(a),15-r*Math.Cos(a)),new Size(r,r),0,amount>50,SweepDirection.Clockwise,true,false);
                }
                c.DrawGeometry(null,fill,g);
            }
            var txt=new FormattedText(symbol,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
               new Typeface("Segoe MDL2 Assets"),12,UI.Brush(tint),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            c.DrawText(txt,new Point(15-txt.Width/2,15-txt.Height/2));
        }
    }
}
