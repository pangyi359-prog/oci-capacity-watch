using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Imaging;
using System.Globalization;

namespace CapacityWatch {
    internal static class Paint {
        public static SolidColorBrush Color(string hex) {
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze();return b;
        }
        public static Path Icon(string data,string ink,double size=18) {
            return new Path { Data=Geometry.Parse(data),Stroke=Color(ink), StrokeThickness=1.65,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                Width=size, Height=size, Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center,SnapsToDevicePixels=false };
        }
        public static readonly string[] NavArt={
            "M2 2 H9 V9 H2 Z M14 2 H21 V9 H14 Z M2 14 H9 V21 H2 Z M14 14 H21 V21 H14 Z",
            "M3 10 A9 9 0 1 1 5 18 M3 4 L3 10 L9 10 M12 7 L12 13 L16 15",
            "M3 17 Q6 15 6 10 A6 6 0 1 1 18 10 Q18 15 21 17 Z M10 20 Q12 24 14 20 M12 2 L12 4",
            "M2 6 H6 M11 6 H22 M2 16 H14 M19 16 H22 M11 6 A2.75 2.75 0 1 1 5.5 6 A2.75 2.75 0 1 1 11 6 M19 16 A2.75 2.75 0 1 1 13.5 16 A2.75 2.75 0 1 1 19 16",
            "M12 5 Q8 1 2 3 L2 19 Q8 17 12 21 Q16 17 22 19 L22 3 Q16 1 12 5 L12 21",
            "M12 2 L21 5 L21 12 Q21 18 12 22 Q3 18 3 12 L3 5 Z M8 12 L11 15 L17 9",
            "M2 12 A10 10 0 1 0 22 12 A10 10 0 1 0 2 12 M2 12 H22 M12 2 C6 7 6 17 12 22 C18 17 18 7 12 2"
        };
        public const string Cpu="M5 5 H19 V19 H5 Z M9 9 H15 V15 H9 Z M8 2 V5 M12 2 V5 M16 2 V5 M8 19 V22 M12 19 V22 M16 19 V22 M2 8 H5 M2 12 H5 M2 16 H5 M19 8 H22 M19 12 H22 M19 16 H22";
        public const string Ram="M2 6 H22 V17 H2 Z M6 9 V13 M10 9 V13 M14 9 V13 M18 9 V13 M6 17 V19 M10 17 V19 M14 17 V19 M18 17 V19";
        public const string Bell="M4 16 Q6 14 6 10 A6 6 0 1 1 18 10 Q18 14 20 16 Z M10 20 Q12 23 14 20";
        static Brush Ink(string hex) {return Color(hex);}
        static void Rect(DrawingContext d,string hex,double x,double y,double w,double h) {
            d.DrawRectangle(Ink(hex),null,new Rect(x,y,w,h));
        }
        static void Geo(DrawingContext d,string hex,string shape) {d.DrawGeometry(Ink(hex),null,Geometry.Parse(shape));}
        static void Stroke(DrawingContext d,string hex,double t,string shape){
            d.DrawGeometry(null,new Pen(Ink(hex),t){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},Geometry.Parse(shape));
        }
        static void Dot(DrawingContext d,string hex,double x,double y,double r) {
            d.DrawEllipse(Ink(hex),null,new Point(x,y),r,r);
        }
        public static void Landscape(Canvas canvas,bool osaka) {
            canvas.Children.Clear();
            var picture=new DrawingGroup();
            using(var d=picture.Open()) {
                d.PushClip(new RectangleGeometry(new Rect(-40,0,505,218),16,16));
                Rect(d,"#01000000",0,0,465,218);
                Dot(d,"#10D8EFFF",318,116,150);
                Dot(d,"#12D8EFFF",318,116,116);
                Dot(d,"#18D8EFFF",318,116,87);
                Dot(d,"#38C9EDFF",318,116,58);
                var arc=new Pen(Ink("#70C1E3FF"),1.15){DashStyle=new DashStyle(new double[]{2.2,4.2},0)};
                d.DrawGeometry(null,arc,Geometry.Parse("M81 160 Q198 -17 376 58 Q434 87 455 138"));
                foreach(Point p in new[]{new Point(146,93),new Point(218,52),new Point(413,85)}) {
                    Dot(d,"#45B8FDFF",p.X,p.Y,9);Dot(d,"#DAFAFFFF",p.X,p.Y,3.3);
                }
                Geo(d,"#42A2CAFF","M53 174 L116 143 158 149 213 107 267 133 319 84 373 127 402 111 469 146 469 220 53 220 Z");
                Geo(d,"#507FB2F4","M86 196 L172 159 226 154 275 124 328 142 427 101 469 122 V224 H86 Z");
                Stroke(d,"#70D0E8FF",1,"M110 135 H168 M123 129 H147 M270 38 H306 M253 43 H282 M353 105 H399 M370 99 H386");
                var random=new Random(17);
                for(int i=0;i<31;i++) {
                    double x=82+i*13,h=random.Next(22,69);
                    Rect(d,i%2==0?"#8873A7F2":"#996298E4",x,186-h,11,h);
                    if(i%4==0)Rect(d,"#8BC0EEFF",x+4,181-h,2,6);
                    for(int j=0;j<h/8;j++) {
                        if(random.Next(3)>0)Rect(d,"#80C6E4FF",x+2,190-h+j*7,3,2);
                        if(random.Next(3)>1)Rect(d,"#80C6E4FF",x+7,190-h+j*7,2,2);
                    }
                }
                Stroke(d,"#BADBFCFF",1.4,"M170 162 L185 84 L200 162 M177 126 H193 M174 143 H196 M185 92 V59 M181 73 H189");
                Geo(d,"#BEDDFF","M174 91 H196 L192 100 H178 Z M178 102 H192 V105 H178 Z");
                Rect(d,"#164396",177,94,16,2);
                Dot(d,"#9BFFDD",185,58,3.2);
                if(osaka) {
                    Geo(d,"#154696","M218 183 L234 152 H391 L404 183Z");
                    Geo(d,"#528FDE","M232 179 L244 152 H351 L359 179 Z");
                    for(int n=0;n<4;n++) {
                        int x=244+n*11,y=156-n*22,w=132-n*22;
                        d.PushTransform(new TranslateTransform(x,y));
                        Rect(d,"#C4DFFE",0,-19,w,20);
                        Rect(d,"#85B4EB",w-25,-19,25,20);
                        for(int k=5;k<w-4;k+=10)Rect(d,k%4==1?"#1F539E":"#3B74B8",k,-11,4,7);
                        Rect(d,"#E1F3FF",0,-2,w,3);
                        d.PushTransform(new ScaleTransform(w/100.0,1));
                        Geo(d,"#103C88","M-10 -11 L10 -26 H90 L110 -11 Q98 -7 80 -9 H20 Q2 -7 -10 -11 Z");
                        Geo(d,"#2966AB","M-10 -11 Q13 -14 22 -29 H76 L94 -13 H15 Z");
                        Stroke(d,"#94E5F3",1.6,"M-10 -12 Q4 -8 28 -11 H72 Q98 -8 110 -12");
                        Geo(d,"#B6DFFD","M26 -10 L47 -25 L68 -10 Z");
                        Geo(d,"#13478C","M35 -10 L47 -19 L59 -10Z");
                        d.Pop();d.Pop();
                    }
                    Geo(d,"#D9EFFF","M283 67 L310 50 L337 67 Z");
                    Geo(d,"#164485","M270 70 Q286 68 306 48 H314 Q333 67 350 70 L338 72 L310 58 281 72Z");
                    Stroke(d,"#BCF9EF",1.5,"M270 69 Q288 66 305 49 H315 Q333 66 350 69");
                    Dot(d,"#FFE396",305,49,2.7);Dot(d,"#FFE396",315,49,2.7);
                }else {
                    Geo(d,"#B1D9FA","M245 177 V100 H273 V177 Z M280 177 V60 L308 50 V177 Z M318 177 V85 H360 V177 Z");
                    for(int j=0;j<13;j++)Rect(d,"#3169AC",286,67+j*8,17,4);
                    for(int j=0;j<9;j++)Rect(d,"#5291D4",324,90+j*9,29,4);
                }
                for(int i=0;i<50;i++) {
                    double x=75+i*8.2;double y=179+Math.Sin(i/3.1)*4;
                    Dot(d,i%3==0?"#2265AF":"#184A99",x,y,random.Next(6,16));
                }
                Geo(d,"#254C97","M60 180 H465 V219 H59 Z");
                Geo(d,"#1B54AD","M10 197 Q119 183 238 193 Q364 205 465 189 V219 H10 Z");
                for(int j=0;j<54;j++)Rect(d,j%3==0?"#BADAFFFF":"#72A6DBFF",random.Next(67,466),random.Next(183,218),random.Next(3,32),1.2);
                Stroke(d,"#B4ABD7FF",2,"M80 193 Q152 160 246 185 M374 182 Q430 159 472 174");
                for(int j=0;j<9;j++)Rect(d,"#80AFD4FF",111+j*14,178+Math.Abs(j-4)*1.2,1.5,9);
                d.Pop();
            }
            picture.ClipGeometry=new RectangleGeometry(new Rect(0,0,465,218));
            var image=new Image {Width=465,Height=218,Source=new DrawingImage(picture),Stretch=Stretch.Fill};
            image.OpacityMask=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0),
                GradientStops=new GradientStopCollection{new GradientStop(Colors.Transparent,0),new GradientStop(Colors.Black,.38)}};
            canvas.Children.Add(image);
        }
    }
}
