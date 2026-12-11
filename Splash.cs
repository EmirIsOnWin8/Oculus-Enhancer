using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    public class SplashForm : Form
    {
        Image logo;

        public SplashForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1040, 590);
            BackColor = Color.Black;
            DoubleBuffered = true;
            Opacity = 0;
            try { logo = Res.LoadImage("OculusLogo.png"); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (logo == null) return;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            int w = 170, h = logo.Height * w / logo.Width;
            e.Graphics.DrawImage(logo, (Width - w) / 2, (Height - h) / 2, w, h);
        }

        async Task Fade(double from, double to, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Opacity = from + (to - from) * sw.ElapsedMilliseconds / ms;
                await Task.Delay(10);
            }
            Opacity = to;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            await Fade(0, 1, 400);
            await Task.Delay(1100);
            await Fade(1, 0, 600);
            Close();
        }
    }
}
