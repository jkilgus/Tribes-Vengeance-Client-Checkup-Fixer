// The Checkup's logo, drawn in code so it is sharp at any size: a dark tile with
// an amber disc ring and a white check mark. The same drawing makes app.ico
// (see tools/MakeIcon.cs), so the window and the file icon always match.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TvCheckup
{
    public static class Logo
    {
        public static void Draw(Graphics g, float size)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float r = size * 0.2f;   // corner radius
            using (var path = RoundRect(0, 0, size, size, r))
            using (var bg = new SolidBrush(TvStyle.HeaderBack))
                g.FillPath(bg, path);

            // Disc ring. Thicker at small sizes so it survives 16x16.
            float ring = size < 24 ? size * 0.13f : size * 0.1f;
            float rad = size * 0.33f, c = size / 2f;
            using (var pen = new Pen(TvStyle.Accent, ring))
                g.DrawEllipse(pen, c - rad, c - rad, rad * 2, rad * 2);

            // Check mark.
            float w = size < 24 ? size * 0.13f : size * 0.095f;
            using (var pen = new Pen(Color.White, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(size * 0.355f, size * 0.51f), new PointF(size * 0.46f, size * 0.62f), new PointF(size * 0.665f, size * 0.385f) });
        }

        public static Bitmap Render(int size)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.Transparent); Draw(g, size); }
            return bmp;
        }

        static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath(); float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    public static class AppInfo
    {
        public const string Name = "Tribes Vengeance Checkup";
        public const string Version = "1.7";

        // The exe's own icon (from app.ico), for the title bar and taskbar.
        public static Icon AppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }
    }
}
