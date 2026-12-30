using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Build an original multiresolution calendar icon. No external resources.
internal static class Icon
{
    static byte[] Render(int n)
    {
        using var b = new Bitmap(n,n,PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(n/64f,n/64f);
        using var shape = new GraphicsPath();
        shape.AddArc(1,1,30,30,180,90);
        shape.AddArc(33,1,30,30,270,90);
        shape.AddArc(33,33,30,30,0,90);
        shape.AddArc(1,33,30,30,90,90);
        shape.CloseFigure();
        using var green = new LinearGradientBrush(new Point(5,0),new Point(52,64),
            Color.FromArgb(16,164,111),Color.FromArgb(3,104,77));
        g.FillPath(green,shape);
        using var white = new Pen(Color.White,3.5f) {LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        g.DrawRectangle(white,13,17,38,34);
        g.DrawLine(white,14,27,50,27);
        g.DrawLine(white,23,12,23,21);
        g.DrawLine(white,41,12,41,21);
        g.DrawLines(white,new[]{new Point(24,38),new Point(30,43),new Point(40,33)});
        using var data = new MemoryStream();
        b.Save(data,ImageFormat.Png);
        return data.ToArray();
    }

    static void Main()
    {
        int[] sizes = {16,24,32,48,64,128,256};
        var images = Array.ConvertAll(sizes,Render);
        using var file = new BinaryWriter(File.Create(@"src\app.ico"));
        file.Write((short)0);
        file.Write((short)1);
        file.Write((short)images.Length);
        int offset = 6 + 16*images.Length;
        for (int i=0; i<images.Length; i++) {
            file.Write((byte)sizes[i]); file.Write((byte)sizes[i]);
            file.Write((short)0); file.Write((short)1); file.Write((short)32);
            file.Write(images[i].Length); file.Write(offset);
            offset += images[i].Length;
        }
        foreach (var data in images) file.Write(data);
    }
}
