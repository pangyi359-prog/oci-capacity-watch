// Draw the project's cloud + pulse mark at native icon resolutions.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
class IconBuilder {
    static byte[] Frame(int px) {
        using(var bmp=new Bitmap(px,px,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(bmp))
        using(var ms=new MemoryStream()) {
            g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(px/40f,px/40f);
            using(var path=new GraphicsPath()) {
                path.AddArc(1,1,19,19,180,90);path.AddArc(20,1,19,19,270,90);
                path.AddArc(20,20,19,19,0,90);path.AddArc(1,20,19,19,90,90);path.CloseFigure();
                using(var fill=new LinearGradientBrush(new Rectangle(0,0,40,40),Color.FromArgb(58,135,255),Color.FromArgb(24,75,201),65))
                    g.FillPath(fill,path);
            }
            using(var pen=new Pen(Color.White,2.45f)) {
                pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                g.DrawBeziers(pen,new[]{new Point(10,26),new Point(4,23),new Point(5,16),new Point(12,15),
                    new Point(15,5),new Point(27,6),new Point(29,16),new Point(37,17),new Point(35,28),new Point(28,28)});
                pen.Color=Color.FromArgb(130,255,213);
                g.DrawLines(pen,new[]{new Point(8,26),new Point(14,26),new Point(17,20),new Point(21,31),new Point(24,23),new Point(29,23)});
            }
            bmp.Save(ms,ImageFormat.Png);return ms.ToArray();
        }
    }
    static void Main(string[] args) {
        int[] sizes={16,24,32,48,64,128,256};
        using(var w=new BinaryWriter(File.Create(args[0]))){
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            var all=new List<byte[]>();
            foreach(var px in sizes){
                byte[] b=Frame(px);all.Add(b);w.Write((byte)px);w.Write((byte)px);
                w.Write((short)0);w.Write((short)1);w.Write((short)32);w.Write(b.Length);w.Write(offset);offset+=b.Length;
            }
            foreach(var b in all)w.Write(b);
        }
    }
}
