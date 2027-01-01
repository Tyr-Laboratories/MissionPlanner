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
            using (var bitmap = new SKBitmap(10, 10))
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                canvas.ClipRect(SKRect.Create(0, 0, 5, 5));
                var saves = canvas.SaveCount;

                using (var g = Graphics.FromCanvas(canvas))
                {
                    g.SetClip(new Rectangle(0, 0, 2, 2));
                    g.TranslateTransform(1, 1);
                    g.ResetClip();
                    Assert.AreEqual(1, canvas.TotalMatrix.TransX, "the matrix");
                    g.FillRectangle(Brushes.Red, -1, -1, 10, 10);
                    g.SetClip(new Rectangle(0, 0, 2, 2));
                }

                Assert.AreEqual(SKColors.Red, bitmap.GetPixel(4, 4));
                Assert.AreEqual(SKColors.White, bitmap.GetPixel(7, 7));
                Assert.AreEqual(saves, canvas.SaveCount, "the canvas is given back");
            }
        }
    }
}
