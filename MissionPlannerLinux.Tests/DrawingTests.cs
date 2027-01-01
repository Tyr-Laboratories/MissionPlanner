using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using Graphics = System.Drawing.Graphics;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class DrawingTests
    {
        [TestMethod]
        public void ClipGoesBackToTheFirst()
        {
            var small = new Rectangle(0, 0, 2, 2);
            foreach (var clip in new Action<Graphics>[]
                     { g => g.SetClip(small), g => g.IntersectClip(small), g => g.Clip = new Region(small) })
                using (var bitmap = new SKBitmap(10, 10))
                using (var canvas = new SKCanvas(bitmap))
                {
                    canvas.Clear(SKColors.White);
                    canvas.ClipRect(SKRect.Create(0, 0, 5, 5));

                    using (var g = Graphics.FromCanvas(canvas))
                    {
                        clip(g);
                        g.TranslateTransform(1, 1);
                        g.ResetClip();
                        Assert.AreEqual(1, canvas.TotalMatrix.TransX, "the matrix");
                        g.FillRectangle(Brushes.Red, -1, -1, 10, 10);
                    }

                    Assert.AreEqual(SKColors.Red, bitmap.GetPixel(4, 4));
                    Assert.AreEqual(SKColors.White, bitmap.GetPixel(7, 7));
                }
        }

        // As a lamp is drawn: bright in its middle, darker to its edge, and nothing beyond it.
        [TestMethod]
        public void APathGradientGoesFromTheMiddleToTheEdge()
        {
            using (var picture = new Bitmap(120, 60))
            using (var graphics = Graphics.FromImage(picture))
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(new Rectangle(0, 0, 100, 50));
                using (var brush = new PathGradientBrush(path) { CenterColor = Color.Red, SurroundColors = new[] { Color.Blue } })
                    graphics.FillRectangle(brush, 0, 0, 120, 60);
                var middle = picture.GetPixel(50, 25);
                var side = picture.GetPixel(75, 25);
                var below = picture.GetPixel(50, 37);
                var edge = picture.GetPixel(97, 25);
                Assert.IsTrue(middle.R > 240 && middle.B < 15, middle.ToString());
                Assert.IsTrue(Math.Abs(side.R - 127) < 15 && Math.Abs(below.R - 127) < 15, side + " " + below);
                Assert.IsTrue(edge.B > 230 && edge.R < 25, edge.ToString());
                Assert.AreEqual(0, picture.GetPixel(110, 55).A, "beyond the edge");

                // the middle can lie elsewhere, and the edge stays; without a colour it is white
                using (var brush = new PathGradientBrush(path) { CenterColor = Color.Red, CenterPoint = new PointF(20, 25) })
                    graphics.FillRectangle(brush, 0, 0, 120, 60);
                middle = picture.GetPixel(20, 25);
                edge = picture.GetPixel(97, 25);
                Assert.IsTrue(middle.R > 240 && middle.G < 15, middle.ToString());
                Assert.IsTrue(edge.R > 240 && edge.G > 230, edge.ToString());
            }
        }
    }
}
