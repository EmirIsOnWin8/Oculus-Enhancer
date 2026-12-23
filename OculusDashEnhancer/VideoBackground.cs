using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace OculusDashEnhancer
{
    public class VideoBackground : Control
    {
        readonly List<Bitmap> frames = new List<Bitmap>();
        readonly Timer timer = new Timer();
        int idx;
        bool paused;

        public event EventHandler FrameChanged;

        public VideoBackground()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            timer.Interval = 50;
            timer.Tick += (s, e) =>
            {
                if (paused || frames.Count == 0) return;
                idx = (idx + 1) % frames.Count;
                if (Visible) Invalidate();
                if (FrameChanged != null) FrameChanged(this, EventArgs.Empty);
            };
        }

        public int LoadedFrameCount { get { return frames.Count; } }

        public Image CurrentFrame
        {
            get { return frames.Count > 0 ? frames[idx] : null; }
        }

        static int ExtractFrameNumber(string resourceName)
        {
            var match = Regex.Match(resourceName, @"frame_(\d+)\.jpg$", RegexOptions.IgnoreCase);
            if (!match.Success) return int.MaxValue;
            int num;
            return int.TryParse(match.Groups[1].Value, out num) ? num : int.MaxValue;
        }

        public bool LoadFramesFromResources(string folderHint, int count = 601)
        {
            ClearFrames();

            var asm = Assembly.GetExecutingAssembly();
            string[] allNames = asm.GetManifestResourceNames();
            string needle = "." + folderHint + ".";

            var orderedMatches = allNames
                .Where(n => n.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0
                         && Regex.IsMatch(n, @"frame_\d+\.jpg$", RegexOptions.IgnoreCase))
                .Select(n => new { Name = n, Number = ExtractFrameNumber(n) })
                .Where(x => x.Number >= 1 && x.Number <= count)
                .OrderBy(x => x.Number)
                .ToList();

            Debug.WriteLine($"[VideoBackground:{folderHint}] Total manifest resources: {allNames.Length}, matched frames: {orderedMatches.Count}");

            if (orderedMatches.Count == 0)
            {
                MessageBox.Show(
                    $"0 frame_ resources matching '.{folderHint}.' were found inside the compiled assembly.\n\n" +
                    "In Solution Explorer, select all frame_*.jpg files under that folder, press F4, set Build Action = Embedded Resource, press Ctrl+Shift+S to save all, and Rebuild.",
                    "VideoBackground Debug",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return false;
            }

            foreach (var item in orderedMatches)
            {
                try
                {
                    using (var stream = asm.GetManifestResourceStream(item.Name))
                    {
                        if (stream == null) continue;
                        using (var temp = Image.FromStream(stream))
                            frames.Add(new Bitmap(temp));
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[VideoBackground:{folderHint}] Failed loading {item.Name}: {ex.Message}");
                }
            }

            if (frames.Count == 0) return false;
            idx = 0;
            timer.Start();
            Invalidate();
            if (FrameChanged != null) FrameChanged(this, EventArgs.Empty);
            return true;
        }

        public void SetLoopPaused(bool isPaused)
        {
            paused = isPaused;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
            if (frames.Count == 0) return;
            e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
            e.Graphics.DrawImage(frames[idx], 0, 0, Width, Height);
        }

        void ClearFrames()
        {
            timer.Stop();
            foreach (var b in frames) b.Dispose();
            frames.Clear();
            idx = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Stop();
                timer.Dispose();
                ClearFrames();
            }
            base.Dispose(disposing);
        }
    }
}