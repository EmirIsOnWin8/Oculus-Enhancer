using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace OculusDashEnhancer.Manager
{
    public enum SharpTileShape
    {
        Rectangle,
        Chamfered,
        DiagonalCut
    }

    public sealed class AlbumLayoutTile
    {
        public string FilePath { get; set; }
        public Rectangle Bounds { get; set; }
        public SharpTileShape Shape { get; set; }
    }

    public static class SharpGridLayoutEngine
    {
        public static List<AlbumLayoutTile> Compute(
            IReadOnlyList<string> filePaths,
            Rectangle containerBounds,
            int targetTileWidth = 220,
            int rowHeight = 148,
            int gap = 10,
            SharpTileShape baseShape = SharpTileShape.Chamfered)
        {
            var result = new List<AlbumLayoutTile>();
            if (filePaths == null || filePaths.Count == 0) return result;

            int usableWidth = Math.Max(240, containerBounds.Width);
            int cols = Math.Max(2, (usableWidth + gap) / (targetTileWidth + gap));
            int totalItems = filePaths.Count;
            int fullRows = totalItems / cols;
            int remainder = totalItems % cols;

            int y = containerBounds.Top;
            int index = 0;

            for (int r = 0; r < fullRows; r++)
            {
                int x = containerBounds.Left;
                for (int c = 0; c < cols; c++)
                {
                    int w = (c == cols - 1)
                        ? (containerBounds.Right - x)
                        : (usableWidth - gap * (cols - 1)) / cols;

                    result.Add(new AlbumLayoutTile
                    {
                        FilePath = filePaths[index++],
                        Bounds = new Rectangle(x, y, Math.Max(40, w), rowHeight),
                        Shape = baseShape
                    });
                    x += w + gap;
                }
                y += rowHeight + gap;
            }

            if (remainder > 0)
            {
                int x = containerBounds.Left;
                int spanCols = cols / remainder;
                int extraCols = cols % remainder;

                for (int i = 0; i < remainder; i++)
                {
                    int thisSpan = spanCols + (i < extraCols ? 1 : 0);
                    int w = (i == remainder - 1)
                        ? (containerBounds.Right - x)
                        : (thisSpan * ((usableWidth - gap * (cols - 1)) / cols)) + Math.Max(0, thisSpan - 1) * gap;

                    result.Add(new AlbumLayoutTile
                    {
                        FilePath = filePaths[index++],
                        Bounds = new Rectangle(x, y, Math.Max(40, w), rowHeight),
                        Shape = baseShape
                    });
                    x += w + gap;
                }
            }

            return result;
        }

        public static GraphicsPath CreateShapePath(Rectangle rect, SharpTileShape shape, int bevel = 14)
        {
            var path = new GraphicsPath();
            int b = Math.Min(bevel, Math.Min(rect.Width, rect.Height) / 3);

            switch (shape)
            {
                case SharpTileShape.Chamfered:
                    path.AddPolygon(new[]
                    {
                        new Point(rect.Left + b, rect.Top),
                        new Point(rect.Right - b, rect.Top),
                        new Point(rect.Right, rect.Top + b),
                        new Point(rect.Right, rect.Bottom - b),
                        new Point(rect.Right - b, rect.Bottom),
                        new Point(rect.Left + b, rect.Bottom),
                        new Point(rect.Left, rect.Bottom - b),
                        new Point(rect.Left, rect.Top + b)
                    });
                    break;

                case SharpTileShape.DiagonalCut:
                    path.AddPolygon(new[]
                    {
                        new Point(rect.Left, rect.Top),
                        new Point(rect.Right - b * 2, rect.Top),
                        new Point(rect.Right, rect.Top + b * 2),
                        new Point(rect.Right, rect.Bottom),
                        new Point(rect.Left + b * 2, rect.Bottom),
                        new Point(rect.Left, rect.Bottom - b * 2)
                    });
                    break;

                default:
                    path.AddRectangle(rect);
                    break;
            }

            path.CloseFigure();
            return path;
        }
    }

    public sealed class HomePhotoAlbumPanel : Panel
    {
        readonly Dictionary<string, Image> cache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        List<string> photoFiles = new List<string>();
        List<AlbumLayoutTile> tiles = new List<AlbumLayoutTile>();
        string selectedPath;

        public SharpTileShape TileShape { get; set; } = SharpTileShape.Chamfered;
        public event Action<string> PhotoActivated;

        public HomePhotoAlbumPanel()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Color.White;
            Padding = new Padding(24, 14, 24, 24);
        }

        public void LoadFolder(string folderPath, bool includeSubfolders = true)
        {
            ClearCache();
            photoFiles.Clear();

            if (!string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath))
            {
                var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp" };
                var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

                photoFiles = Directory.EnumerateFiles(folderPath, "*.*", option)
                    .Where(f =>
                    {
                        if (!exts.Contains(Path.GetExtension(f))) return false;
                        string rel = f.Substring(folderPath.Length).TrimStart('\\', '/');
                        return !rel.StartsWith("_Import", StringComparison.OrdinalIgnoreCase);
                    })
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .ToList();
            }

            RebuildLayout();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            RebuildLayout();
        }

        void RebuildLayout()
        {
            var area = new Rectangle(
                Padding.Left,
                Padding.Top,
                Math.Max(200, ClientSize.Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth),
                148);

            tiles = SharpGridLayoutEngine.Compute(
                photoFiles,
                area,
                targetTileWidth: 220,
                rowHeight: 148,
                gap: 10,
                baseShape: TileShape);

            int maxBottom = tiles.Count == 0 ? 0 : tiles.Max(t => t.Bounds.Bottom) + Padding.Bottom;
            AutoScrollMinSize = new Size(0, maxBottom);
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Point pt = new Point(e.X - AutoScrollPosition.X, e.Y - AutoScrollPosition.Y);
            AlbumLayoutTile hit = tiles.FirstOrDefault(t => t.Bounds.Contains(pt));
            if (hit == null) return;

            selectedPath = hit.FilePath;
            Invalidate();
            if (e.Clicks >= 2 && PhotoActivated != null)
                PhotoActivated(hit.FilePath);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);

            if (tiles.Count == 0)
            {
                TextRenderer.DrawText(
                    g,
                    "No Oculus Home camera captures found in this folder.",
                    Font,
                    new Rectangle(Padding.Left, Padding.Top + 12, Math.Max(200, Width - Padding.Horizontal), 32),
                    Color.FromArgb(135, 140, 150),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                return;
            }

            foreach (var tile in tiles)
            {
                using (GraphicsPath path = SharpGridLayoutEngine.CreateShapePath(tile.Bounds, tile.Shape))
                {
                    var state = g.Save();
                    g.SetClip(path);

                    Image img = GetCachedImage(tile.FilePath);
                    if (img != null)
                        DrawCenterCrop(g, img, tile.Bounds);
                    else
                    {
                        using (var br = new SolidBrush(Color.FromArgb(238, 240, 244)))
                            g.FillRectangle(br, tile.Bounds);
                    }

                    g.Restore(state);

                    bool isSelected = string.Equals(selectedPath, tile.FilePath, StringComparison.OrdinalIgnoreCase);
                    using (var pen = new Pen(isSelected ? Color.FromArgb(0, 120, 255) : Color.FromArgb(215, 220, 228), isSelected ? 2.5f : 1f))
                        g.DrawPath(pen, path);
                }
            }
        }

        static void DrawCenterCrop(Graphics g, Image img, Rectangle dest)
        {
            float srcRatio = (float)img.Width / img.Height;
            float dstRatio = (float)dest.Width / dest.Height;

            Rectangle src;
            if (srcRatio > dstRatio)
            {
                int cropW = (int)(img.Height * dstRatio);
                src = new Rectangle((img.Width - cropW) / 2, 0, cropW, img.Height);
            }
            else
            {
                int cropH = (int)(img.Width / dstRatio);
                src = new Rectangle(0, (img.Height - cropH) / 2, img.Width, cropH);
            }

            g.DrawImage(img, dest, src, GraphicsUnit.Pixel);
        }

        Image GetCachedImage(string path)
        {
            Image existing;
            if (cache.TryGetValue(path, out existing))
                return existing;

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var raw = Image.FromStream(fs))
                {
                    var thumb = new Bitmap(raw, new Size(480, 270));
                    cache[path] = thumb;
                    return thumb;
                }
            }
            catch
            {
                return null;
            }
        }

        void ClearCache()
        {
            foreach (var img in cache.Values)
                if (img != null) img.Dispose();
            cache.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearCache();
            base.Dispose(disposing);
        }
    }
}