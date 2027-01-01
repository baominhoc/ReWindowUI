using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ReWindow
{
    // A single presenter is updated in place. Neither the icon strip nor the
    // clock is rebuilt for a timer tick, track update or volume change.
    internal sealed class IslandView : Grid
    {
        readonly TextBlock title=UI.Text("",14,UI.Ink,true);
        readonly TextBlock detail=UI.Text("",11,UI.Dim);
        readonly TextBlock side=UI.Text("",12,UI.Dim,true);
        readonly TextBlock glyph=UI.Glyph("",15);
        readonly Border badge=UI.Box(null,"#30C89EFF",17);
        readonly Grid mark=new Grid {Width=34,Height=34,VerticalAlignment=VerticalAlignment.Center};
        readonly StackPanel waves=UI.Row();
        readonly TranslateTransform shift=new TranslateTransform();
        readonly RotateTransform spinner=new RotateTransform(0,17,17);
        readonly Path ring=new Path {StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        readonly Border rail=UI.Box(null,"#38FFFFFF",2),level=UI.Box(null,UI.Lilac,2);
        readonly StackPanel lines;
        readonly Ellipse mic=new Ellipse {Width=7,Height=7,Fill=UI.Brush("#FFA1AE"),Stroke=UI.Brush("#320A20"),
            StrokeThickness=1,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom};
        bool moving,spinning;
        string color;
        double renderedProgress=-2;
        public IslandItem Item {get;private set;}

        public IslandView()
        {
            ClipToBounds=true;
            ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            waves.HorizontalAlignment=HorizontalAlignment.Center;
            for(int i=0;i<5;i++) {
                var bar=UI.Box(null,i==2?"#FAE6FF":i%2==0?"#AC9DFF":"#EDB4FF",2);
                bar.Width=2.4;bar.Height=new[]{8,15,19,12,7}[i];
                bar.Margin=new Thickness(0.9,0,0.9,0);
                bar.RenderTransformOrigin=new Point(0.5,0.5);
                bar.RenderTransform=new ScaleTransform(1,1);
                waves.Children.Add(bar);
            }
            mark.Children.Add(badge);mark.Children.Add(glyph);mark.Children.Add(waves);
            ring.RenderTransform=spinner;
            mark.Children.Add(ring);mark.Children.Add(mic);
            rail.Height=3;rail.Margin=new Thickness(0,5,1,4);
            level.HorizontalAlignment=HorizontalAlignment.Left;
            rail.Child=level;
            rail.SizeChanged+=delegate {UpdateLevel();};
            lines=UI.Col(title,detail,rail);
            lines.RenderTransform=shift;
            Grid.SetColumn(lines,1);
            Grid.SetColumn(side,2);
            side.TextAlignment=TextAlignment.Right;
            side.Margin=new Thickness(8,0,8,0);
            Children.Add(mark);Children.Add(lines);Children.Add(side);
            IsVisibleChanged+=delegate {Motion();};
        }

        void Motion()
        {
            bool enabled=IsVisible && UI.Motion && Item!=null && mark.Visibility==Visibility.Visible;
            bool busy=enabled && Item.Busy;
            if(spinning!=busy) {
                spinning=busy;
                spinner.BeginAnimation(RotateTransform.AngleProperty,busy?
                    new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(1100)) { RepeatBehavior=RepeatBehavior.Forever }:null);
            }
            bool run=enabled && Item.Kind==ActivityKind.Media;
            if(moving==run) return;
            moving=run;
            for(int i=0;i<waves.Children.Count;i++) {
                var transform=(ScaleTransform)waves.Children[i].RenderTransform;
                var animation=run?new DoubleAnimation(0.35,1.08,TimeSpan.FromMilliseconds(220+(i*113)%240)) {
                    AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,
                    EasingFunction=new SineEase {EasingMode=EasingMode.EaseInOut}
                }:null;
                transform.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
            }
        }

        void UpdateLevel()
        {
            if(Item!=null && Item.Kind==ActivityKind.Volume)
                level.Width=Math.Max(0,rail.ActualWidth*Math.Max(0,Math.Min(1,Item.Progress)));
        }

        void Progress(double ratio)
        {
            if(ratio==renderedProgress) return;
            renderedProgress=ratio;
            if(ratio<=0) {ring.Data=null;return;}
            if(ratio>=1) {ring.Data=new EllipseGeometry(new Point(17,17),15.5,15.5);return;}
            double a=ratio*Math.PI*2;
            var arc=new StreamGeometry();
            using(var g=arc.Open()) {
                g.BeginFigure(new Point(17,1.5),false,false);
                g.ArcTo(new Point(17+15.5*Math.Sin(a),17-15.5*Math.Cos(a)),
                    new Size(15.5,15.5),0,a>Math.PI,SweepDirection.Clockwise,true,false);
            }
            arc.Freeze();ring.Data=arc;
        }

        public void Present(IslandItem next,string clock,double width,bool micMuted,bool animate)
        {
            bool changed=Item==null || Item.Kind!=next.Kind || (Item.Title!=next.Title &&
                next.Kind!=ActivityKind.Clock && next.Kind!=ActivityKind.Focus);
            Item=next;
            bool idle=next.Kind==ActivityKind.Clock;
            bool compact=width<108;
            bool volume=next.Kind==ActivityKind.Volume;
            bool music=next.Kind==ActivityKind.Media;
            mark.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            mark.Margin=new Thickness(3,0,9,0);
            glyph.Visibility=music?Visibility.Collapsed:Visibility.Visible;
            waves.Visibility=music?Visibility.Visible:Visibility.Collapsed;
            mic.Visibility=micMuted?Visibility.Visible:Visibility.Collapsed;
            glyph.Text=next.Symbol;
            if(next.Accent!=color) {
                color=next.Accent;
                glyph.Foreground=level.Background=ring.Stroke=UI.Brush(color);
                var c=UI.Brush(color).Color;
                badge.Background=new SolidColorBrush(Color.FromArgb(43,c.R,c.G,c.B));
            }
            title.Text=compact?next.Compact:next.Title;
            title.FontSize=idle || next.Kind==ActivityKind.Focus?16:13;
            detail.Text=compact?(idle && next.Detail.Length>5?next.Detail.Substring(5):clock):next.Detail;
            detail.Visibility=(!compact && volume) || detail.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            rail.Visibility=volume && !compact?Visibility.Visible:Visibility.Collapsed;
            side.Text=volume?next.Detail:clock;
            side.Visibility=!idle && width>=183?Visibility.Visible:Visibility.Collapsed;
            if(volume && width>=108 && width<183) title.Text=next.Compact;
            title.TextAlignment=detail.TextAlignment=compact?TextAlignment.Center:TextAlignment.Left;
            UpdateLevel();
            Progress(next.Busy?0.68:volume?-1:next.Progress);
            Motion();
            if(changed && animate && UI.Motion && IsVisible) {
                UI.Animate(shift,TranslateTransform.YProperty,0,190,Profile.AtTop?-8:8);
                UI.Animate(lines,OpacityProperty,1,150,0.12);
            }
        }
    }
}
