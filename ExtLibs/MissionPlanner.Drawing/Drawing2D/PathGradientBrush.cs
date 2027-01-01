using SkiaSharp;

namespace System.Drawing.Drawing2D
{
    public sealed class PathGradientBrush : Brush
    {
        readonly RectangleF _bounds;

        public PathGradientBrush(GraphicsPath ellipsePath)
        {
            _bounds = ellipsePath.GetBounds();
            CenterPoint = new PointF(_bounds.X + _bounds.Width / 2, _bounds.Y + _bounds.Height / 2);
        }

        public PointF CenterPoint { get; set; }

        public Color CenterColor { get; set; }

        public Color[] SurroundColors { get; set; } = {Color.White};

        public PointF FocusScales { get; set; }

        /// <summary>
        /// The gradient of an ellipse, from its centre to its edge. Kept in nativeBrush so Dispose() frees it.
        /// </summary>
        internal SKPaint GetPaint()
        {
            nativeBrush?.Dispose();
            // a circle of radius 1, stretched to the ellipse
            float width = _bounds.Width / 2, height = _bounds.Height / 2;
            float x = _bounds.X + width, y = _bounds.Y + height;
            using (var shader = SKShader.CreateTwoPointConicalGradient(
                       new SKPoint((CenterPoint.X - x) / width, (CenterPoint.Y - y) / height), 0, SKPoint.Empty, 1,
                       new[] {CenterColor.ToSKColor(), SurroundColors[0].ToSKColor()}, null, SKShaderTileMode.Decal,
                       new SKMatrix(width, 0, x, 0, height, y, 0, 0, 1)))
                return nativeBrush = new SKPaint {IsAntialias = true, Style = SKPaintStyle.Fill, Shader = shader};
        }
    }
}
