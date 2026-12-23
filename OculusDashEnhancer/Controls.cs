using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    static class LeftClickOnly
    {
        const int WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_RBUTTONDBLCLK = 0x0206;
        public static bool IsRightButtonMessage(int msg)
        {
            return msg == WM_RBUTTONDOWN || msg == WM_RBUTTONUP || msg == WM_RBUTTONDBLCLK;
        }
    }

    public class GradientPanel : Panel
    {
        public float[] Positions;
        public Color[] Colors;
        public float Angle = 90f;
        public int OverlayAlpha = 0;
        public Image BackgroundFrame;

        public GradientPanel()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
        }

        static Color WithAlpha(Color c, int alpha)
        {
            int a = Math.Max(0, Math.Min(255, alpha));
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width < 1 || Height < 1) return;

            if (BackgroundFrame != null)
            {
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(BackgroundFrame, ClientRectangle);
            }
            else
            {
                e.Graphics.Clear(Color.Black);
            }

            if (Colors == null || Colors.Length == 0)
            {
                int veilAlpha = BackgroundFrame != null ? OverlayAlpha : 255;
                if (veilAlpha > 0)
                {
                    using (var br = new SolidBrush(WithAlpha(Color.Black, veilAlpha)))
                        e.Graphics.FillRectangle(br, ClientRectangle);
                }
                return;
            }

            int alpha = BackgroundFrame != null ? (OverlayAlpha > 0 ? OverlayAlpha : 255) : 255;
            Color[] alphaColors = new Color[Colors.Length];
            for (int i = 0; i < Colors.Length; i++)
                alphaColors[i] = WithAlpha(Colors[i], alpha);

            using (var br = new LinearGradientBrush(ClientRectangle, alphaColors[0], alphaColors[alphaColors.Length - 1], Angle))
            {
                if (Positions != null && Positions.Length == alphaColors.Length)
                    br.InterpolationColors = new ColorBlend { Positions = Positions, Colors = alphaColors };
                e.Graphics.FillRectangle(br, ClientRectangle);
            }
        }
    }

    public class LeftClickLabel : Label
    {
        public LeftClickLabel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            UseCompatibleTextRendering = false;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (Parent != null)
                Parent.Invalidate(new Rectangle(Location, Size), false);
        }

        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }
    }

    public enum FlatButtonVariant
    {
        Primary,
        Secondary,
        Compact
    }

    public enum MediaGlyph
    {
        Play,
        Pause,
        Close
    }

    public class FlatButton : Control
    {
        public static readonly Color Blue = ColorTranslator.FromHtml("#005BB7");
        bool hover;
        float hoverFade; // 0 = outline, 1 = solid white
        DateTime lastFadeTick;
        readonly Timer fadeTimer = new Timer { Interval = 16 };
        FlatButtonVariant variant = FlatButtonVariant.Primary;

        public FlatButtonVariant Variant
        {
            get { return variant; }
            set { variant = value; ApplyVariantMetrics(); ClearLegacyRegion(); Invalidate(); }
        }

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            Cursor = Cursors.Hand;
            ApplyVariantMetrics();
            ClearLegacyRegion();

            fadeTimer.Tick += (s, e) =>
            {
                var now = DateTime.UtcNow;
                float dt = (float)(now - lastFadeTick).TotalSeconds;
                lastFadeTick = now;
                hoverFade = Math.Max(0f, hoverFade - dt / 0.5f); // 0.5s fade back
                Invalidate();
                if (hoverFade <= 0f) fadeTimer.Stop();
            };
        }

        void ApplyVariantMetrics()
        {
            if (variant == FlatButtonVariant.Compact)
            {
                Size = new Size(106, 36);
                Font = MainForm.FontWithWeight(10.5f, OculusWeight.SemiBold);
            }
            else if (variant == FlatButtonVariant.Secondary)
            {
                Size = new Size(152, 36);
                Font = MainForm.FontWithWeight(10.5f, OculusWeight.SemiBold);
            }
            else
            {
                Size = new Size(132, 36);
                Font = MainForm.FontWithWeight(10.5f, OculusWeight.SemiBold);
            }
        }

        void ClearLegacyRegion()
        {
            if (Region != null)
            {
                var old = Region;
                Region = null;
                old.Dispose();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClearLegacyRegion();
        }

        static Color LerpColor(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }

        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            if (variant == FlatButtonVariant.Secondary)
            {
                fadeTimer.Stop();
                hoverFade = 1f; // snap immediately to solid white
            }
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            if (variant == FlatButtonVariant.Secondary)
            {
                lastFadeTick = DateTime.UtcNow;
                fadeTimer.Start(); // fade back over 0.5s
            }
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var bg = Parent != null ? Parent.BackColor : Color.Black;
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color fill, text, border;
            float borderWidth = 1.0f;

            if (!Enabled)
            {
                fill = Color.FromArgb(140, 140, 140);
                text = Color.FromArgb(90, 90, 90);
                border = Color.Transparent;
            }
            else if (variant == FlatButtonVariant.Secondary)
            {
                float t = hover ? 1f : hoverFade;
                Color idleFill = Color.FromArgb(24, 255, 255, 255);
                fill = LerpColor(idleFill, Color.White, t);
                text = LerpColor(Color.FromArgb(235, 235, 238), Color.FromArgb(6, 6, 8), t);
                border = Color.FromArgb((int)(145 + t * 110), 255, 255, 255);
            }
            else
            {
                fill = hover ? Color.FromArgb(220, 220, 224) : Color.White;
                text = Color.FromArgb(6, 6, 8);
                border = Color.Transparent;
            }

            float inset = variant == FlatButtonVariant.Secondary ? 1.0f : 0.5f;
            var rc = new RectangleF(inset, inset, Width - inset * 2f, Height - inset * 2f);
            float r = rc.Height;
            using (var p = new GraphicsPath())
            {
                p.AddArc(rc.X, rc.Y, r, r, 90, 180);
                p.AddArc(rc.Right - r, rc.Y, r, r, 270, 180);
                p.CloseFigure();

                if (fill.A > 0)
                    using (var br = new SolidBrush(fill)) g.FillPath(br, p);

                if (border.A > 0)
                    using (var pen = new Pen(border, borderWidth) { Alignment = PenAlignment.Inset })
                        g.DrawPath(pen, p);
            }

            using (var textBrush = new SolidBrush(text))
            using (var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap
            })
            {
                g.DrawString(Text, Font, textBrush, new RectangleF(0, 0, Width, Height), sf);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                fadeTimer.Stop();
                fadeTimer.Dispose();
                ClearLegacyRegion();
            }
            base.Dispose(disposing);
        }
    }

    public class MediaControlButton : Control
    {
        public MediaGlyph Glyph { get; set; }
        bool hover;

        public MediaControlButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            Size = new Size(34, 34);
            Cursor = Cursors.Hand;
        }

        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fg = !Enabled
                ? Color.FromArgb(95, 95, 102)
                : (hover ? Color.White : Color.FromArgb(195, 195, 202));

            using (var ring = new Pen(hover ? Color.FromArgb(225, 255, 255, 255) : Color.FromArgb(115, 255, 255, 255), 1.3f))
                g.DrawEllipse(ring, 1.5f, 1.5f, Width - 3f, Height - 3f);

            if (Glyph == MediaGlyph.Pause)
            {
                using (var br = new SolidBrush(fg))
                {
                    g.FillRectangle(br, 11, 10, 4, 14);
                    g.FillRectangle(br, 19, 10, 4, 14);
                }
            }
            else if (Glyph == MediaGlyph.Play)
            {
                using (var br = new SolidBrush(fg))
                {
                    g.FillPolygon(br, new[]
                    {
                        new Point(13, 10),
                        new Point(25, 17),
                        new Point(13, 24)
                    });
                }
            }
            else
            {
                using (var pen = new Pen(fg, 1.8f))
                {
                    g.DrawLine(pen, 11, 11, 23, 23);
                    g.DrawLine(pen, 23, 11, 11, 23);
                }
            }
        }
    }

    public class GridTile : Control
    {
        public Image Preview;
        public bool ShowWhiteOutline;
        bool selected;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public GridTile()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
            Cursor = Cursors.Hand;
        }

        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (Preview != null) g.DrawImage(Preview, 0, 0, Width, Height);

            if (!selected)
            {
                if (ShowWhiteOutline)
                {
                    using (var pen = new Pen(Color.FromArgb(210, Color.White), 2f))
                        g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
                }
                return;
            }

            using (var pen = new Pen(Color.White, 6))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(Color.White))
                g.FillPolygon(br, new[] { new Point(0, 0), new Point(36, 0), new Point(0, 36) });
            using (var pen = new Pen(Color.Black, 2f))
                g.DrawLines(pen, new[] { new Point(5, 10), new Point(10, 15), new Point(19, 5) });
        }
    }

    public class CheckBoxLite : Control
    {
        bool isChecked = true;
        public bool Checked { get { return isChecked; } set { isChecked = value; Invalidate(); } }

        public CheckBoxLite()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
            Size = new Size(28, 28);
            Cursor = Cursors.Hand;
        }

        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }

        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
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
        public ColorDot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(Fill))
                e.Graphics.FillEllipse(br, 0, 0, Width - 1, Height - 1);
        }
    }

    public class FolderIcon : Control
    {
        public FolderIcon()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
            Size = new Size(18, 16);
            Cursor = Cursors.Hand;
        }
        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            using (var pen = new Pen(Color.FromArgb(200, 200, 200), 1.3f))
            {
                e.Graphics.DrawLines(pen, new[]
                {
                    new Point(1, 14), new Point(1, 2), new Point(6, 2),
                    new Point(8, 4), new Point(16, 4), new Point(16, 14), new Point(1, 14)
                });
            }
        }
    }

    public class ChromeButton : Control
    {
        public bool IsClose;
        bool hover;
        public ChromeButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
            Size = new Size(46, 32);
        }
        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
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
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color c = hover ? Color.White : Color.FromArgb(165, 165, 165);
            using (var pen = new Pen(c, 1.4f))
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

    public class FadeOverlay : Control
    {
        Image img;
        float alpha;

        public FadeOverlay()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
        }

        public float Alpha
        {
            get { return alpha; }
            set
            {
                alpha = Math.Max(0f, Math.Min(1f, value));
                Invalidate();
                Update();
            }
        }

        public void SetImage(Image i, float a)
        {
            img = i;
            alpha = Math.Max(0f, Math.Min(1f, a));
            Invalidate();
            Update();
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            int a = Math.Max(0, Math.Min(255, (int)(alpha * 255f)));
            if (a <= 0)
            {
                e.Graphics.Clear(Color.Black);
                return;
            }

            if (img == null)
            {
                e.Graphics.Clear(Color.Black);
                using (var br = new SolidBrush(Color.FromArgb(a, Color.Black)))
                    e.Graphics.FillRectangle(br, ClientRectangle);
                return;
            }

            e.Graphics.Clear(Color.Black);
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
                using (var br = new SolidBrush(Color.White))
                    e.Graphics.FillRectangle(br, 0, 0, w, Height);
        }
    }

    public class IconBox : Control
    {
        public Image Image;
        public IconBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            if (Image == null) return;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(Image, 0, 0, Width, Height);
        }
    }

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
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
            Size = new Size(28, 28);
            Cursor = Cursors.Hand;
        }
        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color ring = on ? Color.White : Color.FromArgb(150, 150, 150);
            Color dot = on ? Color.White : Color.FromArgb(150, 150, 150);

            var outer = new Rectangle(2, 2, Width - 5, Height - 5);
            using (var pen = new Pen(ring, 2f)) g.DrawEllipse(pen, outer);
            if (on)
            {
                int d = Width / 2 - 3;
                var inner = new Rectangle((Width - d) / 2, (Height - d) / 2, d, d);
                using (var br = new SolidBrush(dot)) g.FillEllipse(br, inner);
            }
        }
    }

    public class DriveSelector : Control
    {
        readonly List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
        string selected = "C:";
        bool hover;
        public string Selected { get { return selected; } }

        public DriveSelector()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Black;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        }

        protected override void WndProc(ref Message m)
        {
            if (LeftClickOnly.IsRightButtonMessage(m.Msg)) return;
            base.WndProc(ref m);
        }

        public void SetItems(IEnumerable<KeyValuePair<string, string>> list, string select)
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
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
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