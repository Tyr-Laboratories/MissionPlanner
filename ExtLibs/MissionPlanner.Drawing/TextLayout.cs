#if LIBDESKTOP
using System.Collections.Generic;
using System.Drawing.Text;
using System.Text;
using SkiaSharp;

namespace System.Drawing
{
    /// <summary>
    /// The lines of a text in its box. Graphics draws by it and measures by it, so that the two agree. Lines are
    /// broken between words, and inside a word only when it is wider than the box.
    /// </summary>
    sealed class TextLayout
    {
        readonly SKPaint _paint;
        public readonly List<string> Lines = new List<string>();
        public float Width { get; private set; }

        public TextLayout(string text, Font font, SizeF box, StringFormat format)
        {
            _paint = font.GetTextPaint();
            if (string.IsNullOrEmpty(text))
                return;
            if (format.HotkeyPrefix != HotkeyPrefix.None)
                text = WithoutPrefix(text);

            // a size that was measured is often cut to whole pixels, and its text still fits
            if (box.Width > 0)
                box.Width++;
            var wraps = box.Width > 0 && (format.FormatFlags & StringFormatFlags.NoWrap) == 0;
            text = text.Replace("\r\n", "\n");
            // a line break at the very end begins no line
            if (text.EndsWith("\n"))
                text = text.Substring(0, text.Length - 1);
            foreach (var line in text.Split('\n'))
                if (wraps)
                    Wrap(line, box.Width);
                else
                    Lines.Add(line);

            if (format.Trimming == StringTrimming.EllipsisCharacter || format.Trimming == StringTrimming.EllipsisWord)
                Trim(box, font.Height);
            foreach (var line in Lines)
                Width = Math.Max(Width, _paint.MeasureText(line));
        }

        // "&File" is File, and "&&" is &
        static string WithoutPrefix(string text)
        {
            if (text.IndexOf('&') < 0)
                return text;
            var without = new StringBuilder();
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '&' && i + 1 < text.Length)
                    i++;
                without.Append(text[i]);
            }
            return without.ToString();
        }

        void Wrap(string line, float width)
        {
            // the spaces at the end may lie beyond the edge
            while (_paint.MeasureText(line.TrimEnd()) > width)
            {
                var fits = Math.Max(1, (int) _paint.BreakText(line, width));
                var end = line.LastIndexOf(' ', Math.Min(fits, line.Length - 1));
                if (end <= 0 || line.Substring(0, end).Trim().Length == 0)
                    end = fits;
                Lines.Add(line.Substring(0, end).TrimEnd());
                line = line.Substring(end).TrimStart();
            }
            Lines.Add(_paint.MeasureText(line) > width ? line.TrimEnd() : line);
        }

        void Trim(SizeF box, int lineHeight)
        {
            var fit = box.Height > 0 ? Math.Max(1, (int) (box.Height / lineHeight)) : Lines.Count;
            var isCut = Lines.Count > fit;
            if (isCut)
                Lines.RemoveRange(fit, Lines.Count - fit);
            var last = Lines.Count - 1;
            if (box.Width <= 0 || !isCut && _paint.MeasureText(Lines[last]) <= box.Width)
                return;
            const string dots = "…";
            var kept = (int) _paint.BreakText(Lines[last], Math.Max(0, box.Width - _paint.MeasureText(dots)));
            Lines[last] = Lines[last].Substring(0, kept).TrimEnd() + dots;
        }

        static float Shift(StringAlignment alignment, float free) =>
            alignment == StringAlignment.Near ? 0 : alignment == StringAlignment.Center ? free / 2 : free;

        public void Draw(SKCanvas canvas, Font font, RectangleF box, StringFormat format, SKPaint paint)
        {
            var metrics = paint.FontMetrics;
            var height = Lines.Count * font.Height;
            var clips = box.Width > 0 && box.Height > 0 && (Width > box.Width || height > box.Height) &&
                        (format.FormatFlags & StringFormatFlags.NoClip) == 0;
            if (clips)
            {
                canvas.Save();
                canvas.ClipRect(SKRect.Create(box.X, box.Y, box.Width, box.Height));
            }

            // on whole pixels, or the letters are blurred
            var y = (float) Math.Round(box.Y + Shift(format.LineAlignment, box.Height - height) - metrics.Ascent);
            foreach (var line in Lines)
            {
                var width = _paint.MeasureText(line);
                var x = box.X + Shift(format.Alignment, box.Width - width);
                canvas.DrawText(line, x, y, paint);
                if (font.Underline)
                    DrawLine(canvas, x, y + Math.Max(1, metrics.UnderlinePosition ?? 1), width, metrics.UnderlineThickness, paint);
                if (font.Strikeout)
                    DrawLine(canvas, x, y + (metrics.StrikeoutPosition ?? metrics.Ascent / 3), width, metrics.StrikeoutThickness, paint);
                y += font.Height;
            }

            if (clips)
                canvas.Restore();
        }

        static void DrawLine(SKCanvas canvas, float x, float y, float width, float? thickness, SKPaint paint) =>
            canvas.DrawRect(SKRect.Create(x, (float) Math.Round(y), width, Math.Max(1, (float) Math.Round(thickness ?? 1))), paint);
    }
}
#endif
