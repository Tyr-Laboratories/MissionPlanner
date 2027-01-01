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

        public Color[] SurroundColors { get; set; }

        public PointF FocusScales { get; set; }

        /// <summary>
        /// The gradient of an ellipse, from its centre to its edge. Kept in nativeBrush so Dispose() frees it.
        /// </summary>
        internal SKPaint GetPaint()
        {
            nativeBrush?.Dispose();
            // a circle of radius 1, stretched to the ellipse
            var ellipse = new SKMatrix(_bounds.Width / 2, 0, CenterPoint.X, 0, _bounds.Height / 2, CenterPoint.Y, 0, 0, 1);
            using (var shader = SKShader.CreateRadialGradient(SKPoint.Empty, 1,
                       new[] {CenterColor.ToSKColor(), SurroundColors[0].ToSKColor()}, null, SKShaderTileMode.Decal, ellipse))
                return nativeBrush = new SKPaint {IsAntialias = true, Style = SKPaintStyle.Fill, Shader = shader};
        }
    }
}
