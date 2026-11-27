using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: IconGen <out.ico>"); return 1; }
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 256 };
        var blobs = new List<byte[]>();
        foreach (int s in sizes) blobs.Add(Render(s));

        using var fs = File.Create(args[0]);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write((uint)blobs[i].Length);
            w.Write((uint)offset);
            offset += blobs[i].Length;
        }
        foreach (var b in blobs) w.Write(b);
        Console.WriteLine($"wrote {args[0]} ({new FileInfo(args[0]).Length} bytes)");
        return 0;
    }

    static byte[] Render(int s)
    {
        using var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float pad = Math.Max(0.5f, s * 0.02f);
        var bg = new RectangleF(pad, pad, s - 2 * pad, s - 2 * pad);
        using (var gp = Rounded(bg, s * 0.22f))
        using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(0, s), Color.FromArgb(59, 130, 246), Color.FromArgb(30, 58, 138)))
            g.FillPath(br, gp);

        float mw = s * 0.64f, mh = s * 0.42f;
        float mx = (s - mw) / 2f, my = s * 0.19f;
        float sw = Math.Max(1f, s * 0.06f);
        using (var pen = new Pen(Color.White, sw) { LineJoin = LineJoin.Round })
        using (var mp = Rounded(new RectangleF(mx, my, mw, mh), s * 0.08f))
            g.DrawPath(pen, mp);

        float cx = s / 2f, baseY = my + mh + s * 0.10f;
        using (var pen = new Pen(Color.White, sw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(pen, cx, my + mh, cx, baseY);
            g.DrawLine(pen, cx - s * 0.12f, baseY, cx + s * 0.12f, baseY);
        }

        if (s >= 24)
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Segoe UI", s * 0.27f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("%", font, Brushes.White, new RectangleF(mx, my, mw, mh), sf);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}