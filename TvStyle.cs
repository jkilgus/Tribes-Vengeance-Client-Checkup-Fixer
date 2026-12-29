// Shared look for the Tribes: Vengeance community tools (Checkup, Server Host),
// so every tool's window looks like part of one set. Include this file in each
// tool's build. C# 7.3, .NET Framework 4.8, WinForms.
using System;
using System.Drawing;
using System.Windows.Forms;

public static class TvStyle
{
    // Palette: dark header band with a hot amber accent, light body for readability.
    public static readonly Color HeaderBack = Color.FromArgb(22, 24, 27);
    public static readonly Color HeaderText = Color.FromArgb(240, 240, 240);
    public static readonly Color HeaderSub  = Color.FromArgb(160, 166, 173);
    public static readonly Color Accent     = Color.FromArgb(226, 132, 26);   // buttons, highlights
    public static readonly Color AccentDark = Color.FromArgb(186, 104, 14);
    public static readonly Color Body       = Color.FromArgb(242, 242, 242);
    public static readonly Color Card       = Color.White;
    public static readonly Color CardLine   = Color.FromArgb(222, 222, 222);
    public static readonly Color Ok         = Color.FromArgb(22, 128, 60);
    public static readonly Color Warn       = Color.FromArgb(190, 96, 0);
    public static readonly Color Bad        = Color.FromArgb(178, 34, 34);
    public static readonly Color Muted      = Color.FromArgb(110, 110, 110);

    public static Font Ui(float size = 9.5f, FontStyle style = FontStyle.Regular)
    {
        return new Font("Segoe UI", size, style);
    }

    // Applies the base look to a form. Call before adding controls.
    public static void ApplyForm(Form f, string title, Icon icon)
    {
        f.Text = title;
        f.BackColor = Body;
        f.Font = Ui();
        f.StartPosition = FormStartPosition.CenterScreen;
        f.AutoScaleMode = AutoScaleMode.Dpi;
        if (icon != null) f.Icon = icon;
    }

    // The dark band across the top: big title, one line under it. Dock it Top.
    public static Panel MakeHeader(string title, string subtitle, Image logo)
    {
        var p = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = HeaderBack };
        int x = 18;
        if (logo != null)
        {
            var pic = new PictureBox { Image = logo, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48), Location = new Point(16, 12) };
            p.Controls.Add(pic);
            x = 74;
        }
        p.Controls.Add(new Label { Text = title, ForeColor = HeaderText, Font = Ui(15f, FontStyle.Bold), AutoSize = true, Location = new Point(x, 10) });
        p.Controls.Add(new Label { Text = subtitle, ForeColor = HeaderSub, Font = Ui(9.5f), AutoSize = true, Location = new Point(x + 2, 42) });
        // thin accent line under the band
        p.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 3, BackColor = Accent });
        return p;
    }

    public static Button PrimaryButton(string text)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White, Font = Ui(10f, FontStyle.Bold), Height = 34, AutoSize = false, Width = 150, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = AccentDark;
        return b;
    }

    public static Button SecondaryButton(string text)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Color.FromArgb(40, 40, 40), Font = Ui(9.5f), Height = 34, AutoSize = false, Width = 130, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = CardLine;
        return b;
    }

    // Small bold status word, e.g. "OK" in green or "NEEDS FIXING" in amber.
    public static Label StatusLabel(string text, Color color)
    {
        return new Label { Text = text, ForeColor = color, Font = Ui(9f, FontStyle.Bold), AutoSize = true };
    }
}
