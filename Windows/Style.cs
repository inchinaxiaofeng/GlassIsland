using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace ClawdIsland
{
    // Theme-independent geometry. All strokes and text are rendered at the current display DPI.
    internal static class Art
    {
        internal static readonly FontFamily Typeface = new FontFamily("Segoe UI, Microsoft YaHei UI");
        internal static SolidColorBrush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex));
            b.Freeze();
            return b;
        }

        internal static LinearGradientBrush Vertical(params string[] values)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(0,1) };
            for (int i = 0; i < values.Length; ++i)
                b.GradientStops.Add(new GradientStop(Brush(values[i]).Color, i/(values.Length-1.0)));
            b.Freeze();
            return b;
        }

        internal static bool Motion { get { return SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast; } }
        internal static bool SystemDark()
        {
            try
            {
                return Convert.ToInt32(Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1)) == 0;
            }
            catch (Exception) { return false; }
        }

        internal static FrameworkElement Mark(double size)
        {
            var body = Brush("FA6637");
            var canvas = new Canvas { Width=24, Height=18 };
            Action<double,double,double,double,double,Brush> block = (x,y,w,h,r,b) => {
                var rect = new Rectangle { Width=w, Height=h, RadiusX=r, RadiusY=r, Fill=b };
                Canvas.SetLeft(rect,x);
                Canvas.SetTop(rect,y);
                canvas.Children.Add(rect);
            };
            block(0,4,3,6,1.2,body);
            block(21,4,3,6,1.2,body);
            for (int i=5; i<19; i+=4) block(i,11,2.4,6,1,body);
            block(3,1,18,12,3,Vertical("FF7744","F45628"));
            foreach (int x in new[]{8,14}) block(x,5,2,3.3,1,Brush("2F1109"));
            return new Viewbox { Child=canvas, Width=size, Height=size*.75,
                VerticalAlignment=VerticalAlignment.Center };
        }

        static readonly Dictionary<string,string> Paths = new Dictionary<string,string> {
            {"mail","M4,4 H20 Q22,4 22,6 V18 Q22,20 20,20 H4 Q2,20 2,18 V6 Q2,4 4,4 Z M3,6 L11,12 Q12,13 13,12 L21,6"},
            {"next","M9,5 L16,12 L9,19"},
            {"tray","M2,13 L6,5 Q6.5,4 8,4 H16 Q17.5,4 18,5 L22,13 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M2,13 H8 Q8,16 12,16 Q16,16 16,13 H22"},
            {"list","M12,6 H22 M12,17 H22 M2,6 A3.4,3.4 0 1 1 8.8,6 A3.4,3.4 0 1 1 2,6 M2,17 A3.4,3.4 0 1 1 8.8,17 A3.4,3.4 0 1 1 2,17 M4,6 L5,7 7,5"},
            {"chat","M3,7 Q3,3 7,3 H17 Q21,3 21,7 V14 Q21,18 17,18 H11 L6,22 V18 Q3,18 3,14 Z"},
            {"plane","M2,10 L22,2 L15,22 L10,14 Z M10,14 L22,2"},
            {"terminal","M3,6 L9,12 L3,18 M12,18 H21"},
            {"down","M5,9 L12,16 L19,9"},
            {"up","M5,15 L12,8 L19,15"},
            {"plus","M12,4 V20 M4,12 H20"},
            {"close","M6,6 L18,18 M6,18 L18,6"},
            {"go","M5,19 L19,5 M8,5 H19 V16"},
            {"back","M14,5 L7,12 L14,19"},
            {"eye","M2,12 Q6,4.5 12,4.5 Q18,4.5 22,12 Q18,19.5 12,19.5 Q6,19.5 2,12 Z M8.5,12 A3.5,3.5 0 1 1 15.5,12 A3.5,3.5 0 1 1 8.5,12"},
            {"check","M4,12 L9,17 L20,6"},
            {"report","M5,3 Q5,2 6,2 H14 L20,8 V21 Q20,22 19,22 H6 Q5,22 5,21 Z M14,2 V8 H20 M9,13 H16 M9,17 H16"},
            {"large","M3,10 V3 H10 M3,3 L10,10 M14,14 L21,21 M14,21 H21 V14"},
            {"small","M3,10 H10 V3 M3,3 L10,10 M14,14 L21,21 M21,14 H14 V21"},
            {"timer","M3,14 A9,9 0 1 1 21,14 A9,9 0 1 1 3,14 M9,1 H15 M12,1 V5 M12,9 V14 L15,16 M18,7 L20,5"},
            {"circle","M2,12 A10,10 0 1 1 22,12 A10,10 0 1 1 2,12"},
            {"alert","M2,12 A10,10 0 1 1 22,12 A10,10 0 1 1 2,12 M12,6 V13 M12,17 V17.25"},
            {"repeat","M4,11 V9 Q4,5 9,5 H20 L17,2 M20,5 L17,8 M20,13 V15 Q20,19 15,19 H4 L7,22 M4,19 L7,16"},
            {"pause","M8,6 V18 M16,6 V18"},
            {"wifi","M2,8 Q12,-1 22,8 M6,12 Q12,6 18,12 M9,16 Q12,13 15,16 M12,20 V20.3 M3,2 L21,22"}
        };
        internal static FrameworkElement Icon(string name, Brush color, double size, double stroke=2)
        {
            var canvas = new Canvas {Width=24,Height=24};
            canvas.Children.Add(new Path {Data=Geometry.Parse(Paths[name]), Stroke=color,
                StrokeThickness=stroke, StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                Fill=name=="chat" ? color : null});
            return new Viewbox {Width=size, Height=size, Child=canvas, VerticalAlignment=VerticalAlignment.Center};
        }

        internal static FrameworkElement Wave(Brush color, bool animate)
        {
            var bars = new StackPanel {Orientation=Orientation.Horizontal, Height=18,
                VerticalAlignment=VerticalAlignment.Center};
            int i=0;
            foreach (double height in new double[]{5,11,16,9,13,6})
            {
                var transform = new ScaleTransform(1,1);
                var line = new Rectangle { Width=1.65, Height=height, RadiusX=.82, RadiusY=.82,
                    Fill=color, Margin=new Thickness(.75,0,.75,0), VerticalAlignment=VerticalAlignment.Center,
                    RenderTransformOrigin=new Point(.5,.5), RenderTransform=transform };
                bars.Children.Add(line);
                if (animate && Motion)
                {
                    var anim = new DoubleAnimation(1,.32,TimeSpan.FromMilliseconds(380 + (i*41)%146)) {
                        AutoReverse=true, RepeatBehavior=new RepeatBehavior(3),
                        BeginTime=TimeSpan.FromMilliseconds(i*65), EasingFunction=new SineEase() };
                    Timeline.SetDesiredFrameRate(anim,20);
                    line.Loaded += delegate { transform.BeginAnimation(ScaleTransform.ScaleYProperty,anim); };
                    line.Unloaded += delegate { transform.BeginAnimation(ScaleTransform.ScaleYProperty,null); };
                }
                i++;
            }
            return bars;
        }
    }

    internal class Palette
    {
        public bool Dark;
        public Brush Ink, Secondary, Muted, Line, Emphasis, Card, Hover, Selection, Field, Glass, Rim;
        public Brush Orange, Amber, Green, Red, OrangeTint, GreenTint, GreyTint;
        public Brush Blue, BlueTint;
        public Palette(bool dark)
        {
            Dark=dark;
            Ink=Color("151C29","FAFBFF");
            Secondary=Color("424B5D","DCE1EB");
            Muted=Color("586479","BBC3D1");
            Line=Color("1D323747","27FFFFFF");
            Emphasis=Art.Brush("EF5E2F");
            Card=Color("76FFFFFF","19FFFFFF");
            Hover=Color("F9FFFFFF","28FFFFFF");
            Selection=Color("FFFFFFFF","34FFFFFF");
            Field=Color("FFFDFEFF","860F1015");
            Orange=Color("D94B1D","FF8455");
            Amber=Color("B45504","FFB05B");
            Green=Color("00815E","54D9AD");
            Red=Color("C03A41","FF878B");
            OrangeTint=Color("24F97423","31FD8A35");
            GreenTint=Color("1A00A880","202EE8AB");
            GreyTint=Color("10080B16","14FFFFFF");
            Blue=Color("205FBC","8EC0FF");
            BlueTint=Color("183777EA","23518DEE");
            // The glass alone transmits the desktop. Do not change the opacity
            // of the window, text, controls or the caller's agent colors.
            Glass = dark ? Art.Vertical("D2242937","CF151B27","D21A1F2D","CE242C3B") :
                Art.Vertical("D8F7FBFF","CEF0F5FB","D2EAF0F9","D7F6F9FF");
            Rim = dark ? Art.Vertical("DDF7FCFF","44D8EDFF","26CCDCFF","68E1F3FF") :
                Art.Vertical("FFFFFFFF","DCF8FCFF","78A0B4CA","FCFFFFFF");
        }

        internal Grid GlassSurface(bool expanded)
        {
            double radius=expanded ? 27 : 19;
            var result=new Grid { IsHitTestVisible=false };
            var fill=expanded ? Glass : Dark ?
                Art.Vertical("C43D4659","BB19202F","C8141925","BB313B4E") :
                Art.Vertical("DBFBFDFF","BBDDE9F6","C1D9E3F1","D5F8FBFF");
            if (SystemParameters.HighContrast) fill=Color("FFFAFCFF","FF181C25");
            var baseLayer=new Border {
                CornerRadius=new CornerRadius(radius), BorderThickness=new Thickness(1),
                BorderBrush=Rim, Background=fill
            };
            result.Children.Add(baseLayer);
            if (SystemParameters.HighContrast) return result;
            baseLayer.Effect=new DropShadowEffect { BlurRadius=13,ShadowDepth=2,Direction=270,
                Opacity=Dark ? .29 : .20, Color=Art.Brush("080F1D").Color };
            // A soft diagonal reflection and a narrow inner bevel follow the
            // entire silhouette, including while the capsule unfolds.
            var shine=new LinearGradientBrush { StartPoint=new Point(0,0),EndPoint=new Point(1,.76) };
            shine.GradientStops.Add(new GradientStop(Art.Brush(Dark?"2FFFFFFF":"78FFFFFF").Color,0));
            shine.GradientStops.Add(new GradientStop(Art.Brush(Dark?"07CDDEFF":"23FFFFFF").Color,.34));
            shine.GradientStops.Add(new GradientStop(Art.Brush("00FFFFFF").Color,.52));
            shine.GradientStops.Add(new GradientStop(Art.Brush(Dark?"14A2DFFF":"32D3EFFF").Color,1));
            shine.Freeze();
            result.Children.Add(new Border {
                Margin=new Thickness(1), CornerRadius=new CornerRadius(radius-1), Background=shine,
                BorderThickness=new Thickness(1),
                BorderBrush=Dark ? Art.Vertical("48FFFFFF","0AFFFFFF","06000000","328DB8E0") :
                    Art.Vertical("CBFFFFFF","1FFFFFFF","160D264B","52FFFFFF")
            });
            var gleam=new LinearGradientBrush(Art.Brush("00FFFFFF").Color,
                Art.Brush("00FFFFFF").Color,new Point(0,0),new Point(1,0));
            gleam.GradientStops.Add(new GradientStop(Art.Brush(Dark?"A8FFFFFF":"F0FFFFFF").Color,.32));
            gleam.Freeze();
            result.Children.Add(new Border { Background=gleam, Height=1, VerticalAlignment=VerticalAlignment.Top,
                Margin=new Thickness(radius,1,radius,0) });
            if (expanded)
            {
                result.Children.Add(new Path { Data=Geometry.Parse("M1,8 L8,1 M5,9 L9,5"),
                    Stroke=Color("98647793","99D3E3FA"), StrokeThickness=1.2, Width=11, Height=11,
                    StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
                    HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Bottom,
                    Margin=new Thickness(0,0,10,10) });
            }
            return result;
        }
        public Brush Color(string light,string dark) { return Art.Brush(Dark ? dark : light); }
    }
}
