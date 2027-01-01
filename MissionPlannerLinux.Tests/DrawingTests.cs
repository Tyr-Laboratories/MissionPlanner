using System;
using System.Drawing;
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
    }
}
