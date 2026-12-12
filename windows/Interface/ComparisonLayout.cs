using System;
using System.Windows;

namespace Luce
{
    // All coordinates here are WPF logical units. Only the pixel-to-screen scale depends on DPI.
    static class Viewport
    {
        public static double Fit(Size pixels, double width, double height, double dpi)
        {
            return Math.Min(1, dpi * Math.Min(width / pixels.Width, height / pixels.Height));
        }

        public static Rect Place(Size pixels, double width, double height, double scale, ref Vector offset)
        {
            double imageWidth = pixels.Width * scale;
            double imageHeight = pixels.Height * scale;
            offset.X = Constrain(offset.X, imageWidth - width);
            offset.Y = Constrain(offset.Y, imageHeight - height);
            return new Rect((width - imageWidth) / 2 + offset.X, (height - imageHeight) / 2 + offset.Y,
                imageWidth, imageHeight);
        }

        static double Constrain(double offset, double overflow)
        {
            double limit = Math.Max(0, overflow / 2);
            return Math.Min(limit, Math.Max(-limit, offset));
        }
    }

    static class ComparisonLayout
    {
        public const int MaxPhotos = 6;
        public const double CaptionHeight = 26;
        const double Gap = 2;
        const double MinimumWidth = 125;
        const double MinimumPhotoHeight = 58;

        // A short final row stays centred and has exactly the same cell size as the rows above.
        public static Rect[] Arrange(double width, double height, Size[] photos)
        {
            int count = photos.Length;
            if (count == 0) return new Rect[0];
            int columns = ChooseColumns(width, height, photos);
            double cellWidth = width / columns;
            double cellHeight = height / Math.Ceiling((double)count / columns);
            var cells = new Rect[count];
            for (int i = 0; i < count; i++)
            {
                int row = i / columns;
                int inRow = Math.Min(columns, count - row * columns);
                double x = (i % columns + (columns - inRow) / 2.0) * cellWidth;
                cells[i] = new Rect(x + Gap / 2, row * cellHeight + Gap / 2,
                    Math.Max(0, cellWidth - Gap), Math.Max(0, cellHeight - Gap));
            }
            return cells;
        }

        static int ChooseColumns(double width, double height, Size[] photos)
        {
            // Also handle transient sizes while the window switches displays or opens a panel.
            int best = Math.Min(photos.Length, Math.Max(1, (int)(width / (MinimumWidth + Gap))));
            double bestScore = -1;
            for (int columns = 1; columns <= photos.Length; columns++)
            {
                int rows = (photos.Length + columns - 1) / columns;
                double w = width / columns - Gap;
                double h = height / rows - CaptionHeight - Gap;
                if (w < MinimumWidth || h < MinimumPhotoHeight) continue;

                // Sum the square roots of fitted areas so a panorama cannot dominate the grid.
                double score = 0;
                foreach (var photo in photos)
                {
                    double aspect = photo.IsEmpty ? 1.5 : photo.Width / photo.Height;
                    score += Math.Min(h, w / aspect) * Math.Sqrt(aspect);
                }
                if (score <= bestScore) continue;
                bestScore = score;
                best = columns;
            }
            return best;
        }
    }
}
