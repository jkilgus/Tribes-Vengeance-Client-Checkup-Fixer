// Writes app.ico from Logo.Draw, so the file icon matches the window's logo.
// Build: build.ps1 -Console -Sources tools/MakeIcon.cs,src/Logo.cs,<exe-build>/TvStyle.cs -Out MakeIcon.exe
// Run:   MakeIcon.exe app.ico
// Sizes up to 128 are stored as 32-bit bitmaps (what every Windows reads);
// 256 is stored as PNG, as Windows expects for the big size.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

static class MakeIcon
{
    static void Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = new List<byte[]>();
        foreach (int s in sizes)
            using (var bmp = TvCheckup.Logo.Render(s))
                images.Add(s == 256 ? Png(bmp) : Dib(bmp));
        using (var f = new BinaryWriter(File.Create(args[0])))
        {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)0); f.Write((byte)0); f.Write((short)1); f.Write((short)32);
                f.Write(images[i].Length); f.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) f.Write(img);
        }
        Console.WriteLine("wrote " + args[0]);
    }

    static byte[] Png(Bitmap b) { using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }

    static byte[] Dib(Bitmap b)
    {
        int w = b.Width, h = b.Height;
        var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w * 4, w * 4);
        b.UnlockBits(data);
        int maskRow = ((w + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var o = new BinaryWriter(ms))
        {
            o.Write(40); o.Write(w); o.Write(h * 2); o.Write((short)1); o.Write((short)32);
            o.Write(0); o.Write(w * h * 4 + maskRow * h); o.Write(0); o.Write(0); o.Write(0); o.Write(0);
            for (int y = h - 1; y >= 0; y--) o.Write(px, y * w * 4, w * 4);   // bottom-up BGRA
            o.Write(new byte[maskRow * h]);                                    // AND mask: alpha does the work
            return ms.ToArray();
        }
    }
}
