using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReWindow
{
    // Only the glass is translucent. Text and app icons are drawn at full opacity.
    internal sealed class GlassSurface : Border
    {
        static readonly Brush VioletWash=Wash("#342852","#100F22","#776E91");
        static readonly Brush CenterWash=Wash("#271B42","#08060F","#2D2244");
        static readonly Brush FrostWash=Wash("#09151F","#142532","#E1F3FF");
        static readonly Brush UpperGlow=Glow("#936E35FF",new Point(-0.05,0.21),0.66,0.51);
        static readonly Brush LowerGlow=Glow("#834141FF",new Point(-0.08,0.74),0.62,0.55);
        static readonly Brush CoolGlow=Glow("#274EE8FF",new Point(0.93,0.10),0.75,0.70);
        static readonly Brush Card=Wash("#0CFFFFFF","#2116092F","#28150D26");
        static readonly Brush AccentCard=Wash("#26DCD1FF","#27372775","#392C1957");
        static readonly Brush CardEdge=Rim(0.48);
        internal static readonly Brush Edge=Rim(1);
        readonly bool center;
        bool active;
        public bool Active {
            get {return active;}
            set {if(active!=value) {active=value;InvalidateVisual();}}
        }

        public GlassSurface(bool panel,bool center)
        {
            this.center=center;
            CornerRadius=new CornerRadius(panel?34:27);
            BorderBrush=SystemParameters.HighContrast?UI.Brush(UI.Ink):Edge;
            BorderThickness=new Thickness(1);
        }

        public static void Coat(Border b,bool accent)
        {
            b.Background=SystemParameters.HighContrast?UI.Brush("#000000"):(accent?AccentCard:Card);
            b.BorderBrush=SystemParameters.HighContrast?UI.Brush(UI.Ink):CardEdge;
            b.BorderThickness=new Thickness(1);
        }

        static Brush Wash(string top,string middle,string bottom)
        {
            var g=new LinearGradientBrush(UI.Brush(top).Color,UI.Brush(bottom).Color,90);
            g.GradientStops.Add(new GradientStop(UI.Brush(middle).Color,0.42));
            g.Freeze();
            return g;
        }

        // The border samples one continuous reflection. Its width never
        // changes, and the side facing away from the light nearly disappears.
        static Brush Rim(double strength)
        {
            var unit=new Rect(0,0,1,1);
            var reflection=new DrawingGroup();
            using(var dc=reflection.Open()) {
                dc.DrawRectangle(Wash("#1AC6E8FF","#0CF5F9FF","#49E5E9FF"),null,unit);
                dc.DrawRectangle(Glow("#C0F0FEFF",new Point(0.69,-0.02),0.36,0.55),null,unit);
                dc.DrawRectangle(Glow("#5BE1EEFF",new Point(0.01,0.12),0.23,0.42),null,unit);
                dc.DrawRectangle(Glow("#9CF7F8FF",new Point(0.17,1.02),0.47,0.55),null,unit);
                dc.DrawRectangle(Glow("#4CD2F2FF",new Point(0.97,0.89),0.22,0.36),null,unit);
            }
            var brush=new DrawingBrush(reflection) {Stretch=Stretch.Fill,Opacity=strength};
            brush.Freeze();
            return brush;
        }

        static Brush Glow(string color,Point origin,double rx,double ry)
        {
            var c=UI.Brush(color).Color;
            var glow=new RadialGradientBrush(c,Color.FromArgb(0,c.R,c.G,c.B)) {
                Center=origin,GradientOrigin=origin,RadiusX=rx,RadiusY=ry
            };
            glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(c.A*0.32),c.R,c.G,c.B),0.53));
            glow.Freeze();
            return glow;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var box=new Rect(RenderSize);
            double r=CornerRadius.TopLeft;
            if(!UI.Transparency) {
                dc.DrawRoundedRectangle(UI.Brush(SystemParameters.HighContrast?"#000000":"#1A122B"),null,box,r,r);
            } else {
                // Apply the tint once to the entire wash, so overlapping accents
                // cannot accumulate opacity. The desktop itself shows through.
                dc.PushOpacity(Profile.GlassTint/100.0);
                bool violet=Profile.VioletGlass;
                dc.DrawRoundedRectangle(violet?(center?CenterWash:VioletWash):FrostWash,null,box,r,r);
                if(violet) {
                    dc.DrawRoundedRectangle(UpperGlow,null,box,r,r);
                    dc.DrawRoundedRectangle(LowerGlow,null,box,r,r);
                } else dc.DrawRoundedRectangle(CoolGlow,null,box,r,r);
                if(active) dc.DrawRoundedRectangle(UI.Brush(violet?"#A8AD83FF":"#9F93EBFF"),null,box,r,r);
                dc.Pop();
            }
            base.OnRender(dc);
        }
    }
}
