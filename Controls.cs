using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    public class GradientPanel : Panel
    {
        public float[] Positions;
        public Color[] Colors;
        public float Angle = 90f;
        public GradientPanel() { DoubleBuffered = true; ResizeRedraw = true; }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width < 1 || Height < 1 || Colors == null) return;
            using (var br = new LinearGradientBrush(ClientRectangle, Colors[0], Colors[Colors.Length - 1], Angle))
            {
                br.InterpolationColors = new ColorBlend { Positions = Positions, Colors = Colors };
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }
    }

    public class FlatButton : Control
    {
        public static readonly Color Blue = ColorTranslator.FromHtml("#005BB7");
        bool hover;
        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 14f, FontStyle.Bold);
        }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            Color c = !Enabled ? Color.FromArgb(14, 63, 120) : hover ? ControlPaint.Light(Blue, 0.15f) : Blue;
            using (var p = new GraphicsPath())
            using (var br = new SolidBrush(c))
            {
                int r = 6; var rc = new Rectangle(0, 0, Width - 1, Height - 1);
                p.AddArc(rc.X, rc.Y, r, r, 180, 90);
                p.AddArc(rc.Right - r, rc.Y, r, r, 270, 90);
                p.AddArc(rc.Right - r, rc.Bottom - r, r, r, 0, 90);
                p.AddArc(rc.X, rc.Bottom - r, r, r, 90, 90);
                p.CloseFigure();
                g.FillPath(br, p);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Color.White : Color.FromArgb(124, 143, 166),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public class GridTile : Control
    {
        public Image Preview;
        bool selected;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }
        public GridTile() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); Cursor = Cursors.Hand; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (Preview != null) g.DrawImage(Preview, 0, 0, Width, Height);
            if (!selected) return;
            using (var pen = new Pen(FlatButton.Blue, 8))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(FlatButton.Blue))
                g.FillPolygon(br, new[] { new Point(0, 0), new Point(36, 0), new Point(0, 36) });
            using (var pen = new Pen(Color.White, 2f))
                g.DrawLines(pen, new[] { new Point(5, 10), new Point(10, 15), new Point(19, 5) });
        }
    }

    public class CheckBoxLite : Control
    {
        bool isChecked = true;
        public bool Checked { get { return isChecked; } set { isChecked = value; Invalidate(); } }
        public CheckBoxLite() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); Size = new Size(28, 28); Cursor = Cursors.Hand; }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            using (var pen = new Pen(Color.FromArgb(200, 200, 200), 2f))
                g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
            if (!isChecked) return;
            using (var pen = new Pen(Color.FromArgb(220, 220, 220), 2f))
                g.DrawLines(pen, new[] { new Point(7, 14), new Point(12, 19), new Point(21, 8) });
        }
    }

    public class ColorDot : Control
    {
        public Color Fill = Color.Teal;
        public ColorDot() { SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true); BackColor = Color.Transparent; }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(Fill))
                e.Graphics.FillEllipse(br, 0, 0, Width - 1, Height - 1);
        }
    }

    public class FolderIcon : Control
    {
        public FolderIcon() { SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true); BackColor = Color.Transparent; Size = new Size(18, 16); Cursor = Cursors.Hand; }
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var pen = new Pen(ColorTranslator.FromHtml("#868686"), 1.3f))
            {
                e.Graphics.DrawLines(pen, new[] { new Point(1, 14), new Point(1, 2), new Point(6, 2), new Point(8, 4), new Point(16, 4), new Point(16, 14), new Point(1, 14) });
            }
        }
    }
}

namespace OculusDashEnhancer
{
    public class ChromeButton : Control
    {
        public bool IsClose;
        bool hover;
        public ChromeButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(46, 32);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            var f = FindForm();
            if (f != null) { if (IsClose) f.Close(); else f.WindowState = FormWindowState.Minimized; }
            base.OnClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover)
                using (var br = new SolidBrush(IsClose ? Color.FromArgb(232, 17, 35) : Color.FromArgb(40, 255, 255, 255)))
                    g.FillRectangle(br, 0, 0, Width, Height);
            using (var pen = new Pen(Color.White, 1.2f))
            {
                if (IsClose)
                {
                    g.DrawLine(pen, 18, 11, 28, 21);
                    g.DrawLine(pen, 28, 11, 18, 21);
                }
                else g.DrawLine(pen, 18, 16, 28, 16);
            }
        }
    }
}

namespace OculusDashEnhancer
{
    public class FadeOverlay : Control
    {
        Image img;
        float alpha;
        public FadeOverlay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
        public float Alpha { get { return alpha; } set { alpha = value; Invalidate(); Update(); } }
        public void SetImage(Image i, float a) { img = i; alpha = a; Invalidate(); Update(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            if (img == null || alpha <= 0f) return;
            var cm = new System.Drawing.Imaging.ColorMatrix(new float[][]
            {
                new float[] { alpha, 0, 0, 0, 0 },
                new float[] { 0, alpha, 0, 0, 0 },
                new float[] { 0, 0, alpha, 0, 0 },
                new float[] { 0, 0, 0, 1, 0 },
                new float[] { 0, 0, 0, 0, 1 }
            });
            using (var ia = new System.Drawing.Imaging.ImageAttributes())
            {
                ia.SetColorMatrix(cm);
                e.Graphics.DrawImage(img, new Rectangle(0, 0, Width, Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
            }
        }
    }
}

namespace OculusDashEnhancer
{
    public class ProgressBarLite : Control
    {
        double v;
        public double Value { get { return v; } set { v = Math.Max(0, Math.Min(1, value)); Invalidate(); } }
        public ProgressBarLite()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            Height = 9;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.FromArgb(154, 154, 154));
            int w = (int)Math.Round(Width * v);
            if (w > 0)
                using (var br = new SolidBrush(FlatButton.Blue))
                    e.Graphics.FillRectangle(br, 0, 0, w, Height);
        }
    }

    public class IconBox : Control
    {
        public Image Image;
        public IconBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Image == null) return;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(Image, 0, 0, Width, Height);
        }
    }
}

namespace OculusDashEnhancer
{
    public class RadioToggle : Control
    {
        bool on;
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get { return on; }
            set { on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }
        public RadioToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(28, 28);
            Cursor = Cursors.Hand;
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color ring = on ? FlatButton.Blue : Color.FromArgb(134, 134, 134);
            Color shade = on ? Color.FromArgb(168, 204, 240) : Color.FromArgb(201, 201, 201);
            Color dot = on ? FlatButton.Blue : Color.FromArgb(134, 134, 134);

            var outer = new Rectangle(2, 2, Width - 5, Height - 5);
            using (var br = new SolidBrush(shade)) g.FillEllipse(br, outer);
            using (var pen = new Pen(ring, 2f)) g.DrawEllipse(pen, outer);
            int d = Width / 2 - 1;
            var inner = new Rectangle((Width - d) / 2, (Height - d) / 2, d, d);
            using (var br = new SolidBrush(dot)) g.FillEllipse(br, inner);
        }
    }

    public class DriveSelector : Control
    {
        readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> items =
            new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
        string selected = "C:";
        bool hover;
        public string Selected { get { return selected; } }

        public DriveSelector()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        }

        public void SetItems(System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, string>> list, string select)
        {
            items.Clear(); items.AddRange(list);
            selected = select;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (!Enabled || items.Count == 0) return;
            var menu = new ContextMenuStrip
            {
                BackColor = Color.FromArgb(43, 45, 48),
                ForeColor = Color.FromArgb(171, 186, 192),
                Font = new Font("Segoe UI", 10f),
                ShowImageMargin = false
            };
            foreach (var it in items)
            {
                var drive = it.Key;
                var mi = new ToolStripMenuItem(it.Value) { Checked = drive == selected };
                mi.Click += (s, a) => { selected = drive; Invalidate(); };
                menu.Items.Add(mi);
            }
            menu.Show(this, new Point(0, Height));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            var rc = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var br = new SolidBrush(Color.FromArgb(hover && Enabled ? 52 : 43, hover && Enabled ? 55 : 45, hover && Enabled ? 59 : 48)))
                g.FillRectangle(br, rc);
            using (var pen = new Pen(Color.FromArgb(85, 88, 92)))
                g.DrawRectangle(pen, rc);
            Color text = Enabled ? Color.FromArgb(171, 186, 192) : Color.FromArgb(110, 118, 122);
            TextRenderer.DrawText(g, selected, Font, new Rectangle(8, 0, Width - 26, Height), text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            using (var pen = new Pen(text, 1.6f))
            {
                int cx = Width - 14, cy = Height / 2;
                g.DrawLines(pen, new[] { new Point(cx - 4, cy - 2), new Point(cx, cy + 2), new Point(cx + 4, cy - 2) });
            }
        }
    }
}