using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

internal sealed class Label
{
    public string Text;
    public Point Center;
    public Label(string text, int x, int y) { Text = text; Center = new Point(x,y); }
}

internal sealed class Reader
{
    private readonly OcrEngine engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"))
        ?? throw new InvalidOperationException("系统缺少简体中文 OCR，请安装 Windows 中文光学字符识别组件。");

    // Chinese OCR sometimes ignores an isolated two-character word. Supply a
    // neutral prefix only in blank space and require it back in the result.
    internal string ShortButton(Bitmap image, float scale, Rectangle area)
    {
        using var button = scale == 1 ? image.Clone(area,image.PixelFormat) : new Bitmap(area.Width, area.Height);
        if (scale != 1) using (var g = Graphics.FromImage(button)) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image,new Rectangle(0,0,area.Width,area.Height),
                area.Left*scale,area.Top*scale,area.Width*scale,area.Height*scale,GraphicsUnit.Pixel);
        }
        int bg = button.GetPixel(9,14).G;
        int first = button.Width, last = 0;
        for (int i=7; i<button.Width-7; i++)
            for (int j=4; j<button.Height-4; j++)
                if (Math.Abs(button.GetPixel(i,j).G-bg)>65) {
                    first = Math.Min(i,first);
                    last = Math.Max(i,last);
                }
        if (first < 36 || last-first < 17 || last-first > 31 ||
            Math.Abs((last+first) / 2 - button.Width / 2) > 5) return null;
        foreach (var prefix in new[]{"操作","按钮"}) {
            using var copy = (Bitmap)button.Clone();
            using (var g = Graphics.FromImage(copy))
            using (var font = new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel)) {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.DrawString(prefix,font,bg > 128 ? Brushes.Black : Brushes.White,first-34,2);
            }
            foreach (int z in new[]{2,3}) {
                string s = string.Concat(Read(copy,1,new Rectangle(Point.Empty,button.Size),z,1.3f).Select(l=>l.Text));
                if (s == prefix+"领取" || s == prefix+"签到") return s.Substring(2);
            }
        }
        return null;
    }

    // All coordinates are in client-area DIPs. Upsample small text for Chinese OCR.
    internal List<Label> Read(Bitmap image, float scale, Rectangle area, int zoom = 3, float contrast = 1)
    {
        int w = area.Width * zoom, h = area.Height * zoom;
        using var buffer = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(buffer)) {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, new Rectangle(0, 0, w, h), area.Left * scale, area.Top * scale,
                area.Width * scale, area.Height * scale, GraphicsUnit.Pixel);
        }
        var bits = buffer.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var bytes = new byte[bits.Stride * h];
        try { Marshal.Copy(bits.Scan0, bytes, 0, bytes.Length); }
        finally { buffer.UnlockBits(bits); }
        var gray = new byte[w*h];
        int[] histogram = new int[256];
        for (int i = 0, k = 0; i < gray.Length; i++, k += 4) {
            gray[i] = (byte)((bytes[k] * 29 + bytes[k+1] * 150 + bytes[k+2] * 77) >> 8);
            histogram[gray[i]]++;
        }
        int bg = Array.IndexOf(histogram, histogram.Max());
        for (int i = 0; i < gray.Length; i++) {
            int ink = bg < 128 ? gray[i] - bg : bg - gray[i];
            gray[i] = (byte)(255 - Math.Min(255, Math.Max(0, ink * contrast)));
        }
        using var frame = new SoftwareBitmap(BitmapPixelFormat.Gray8, w, h, BitmapAlphaMode.Ignore);
        frame.CopyFromBuffer(gray.AsBuffer());
        var result = engine.RecognizeAsync(frame).AsTask().GetAwaiter().GetResult();
        var labels = new List<Label>();
        foreach (var line in result.Lines) {
            var rects = line.Words.Select(t => t.BoundingRect).ToList();
            if (rects.Count == 0) continue;
            var x = (rects.Min(t=>t.Left) + rects.Max(t=>t.Right)) / (2*zoom);
            var y = (rects.Min(t=>t.Top) + rects.Max(t=>t.Bottom)) / (2*zoom);
            labels.Add(new Label(string.Concat(line.Words.Select(t=>t.Text)).Replace(" ",""),
                area.X + (int)Math.Round(x), area.Y + (int)Math.Round(y)));
        }
        return labels;
    }
}
