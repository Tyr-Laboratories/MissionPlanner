using System;
using System.Drawing;
using System.Linq;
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

        // What is appended works on what the transforms before it have made.
        [TestMethod]
        public void AnAppendedTransformComesLast()
        {
            void Is(SKPoint expected, Action<Graphics> transform)
            {
                using (var bitmap = new SKBitmap(10, 10))
                using (var canvas = new SKCanvas(bitmap))
                using (var g = Graphics.FromCanvas(canvas))
                {
                    g.RotateTransform(90);
                    g.TranslateTransform(5, 0);
                    transform(g);
                    var at = canvas.TotalMatrix.MapPoint(2, 0);
                    Assert.IsTrue(SKPoint.Distance(expected, at) < 0.001, at + " in place of " + expected);
                }
            }

            Is(new SKPoint(0, 7), g => { });
            Is(new SKPoint(10, 8), g => g.TranslateTransform(10, 1, MatrixOrder.Append));
            Is(new SKPoint(0, 21), g => g.ScaleTransform(2, 3, MatrixOrder.Append));
            Is(new SKPoint(-7, 0), g => g.RotateTransform(90, MatrixOrder.Append));
        }

        [TestMethod]
        public void AMatrixMovesPoints()
        {
            var matrix = new Matrix();
            matrix.RotateAt(90, new PointF(10, 10));
            var whole = new[] { new Point(13, 10), new Point(10, 12) };
            matrix.TransformPoints(whole);
            CollectionAssert.AreEqual(new[] { new Point(10, 13), new Point(8, 10) }, whole);
            var parts = new[] { new PointF(13.5f, 10) };
            matrix.TransformPoints(parts);
            Assert.AreEqual(new PointF(10, 13.5f), parts[0]);
        }

        // As on Windows. Else two lines beside one another cover each other, and a control has no upper and no left edge.
        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ALineLiesOnWholePixels(bool system)
        {
            Pen Pen(Color color) => system ? color == Color.Red ? Pens.Red : Pens.Lime : new Pen(color);
            using (var picture = new Bitmap(12, 12))
            using (var graphics = Graphics.FromImage(picture))
            {
                graphics.Clear(Color.Black);
                graphics.DrawLine(Pen(Color.Red), 0, 0, 11, 0);
                graphics.DrawLine(Pen(Color.Lime), 0, 1, 11, 1);
                graphics.DrawLine(Pen(Color.Red), 0, 2, 0, 11);
                graphics.DrawLine(Pen(Color.Lime), 1, 2, 1, 11);
                graphics.DrawRectangle(Pen(Color.Red), 4, 4, 5, 5);
                graphics.DrawRectangle(Pen(Color.Lime), 5, 5, 3, 3);
                Assert.AreEqual(@"rrrrrrrrrrrr
gggggggggggg
rg..........
rg..........
rg..rrrrrr..
rg..rggggr..
rg..rg..gr..
rg..rg..gr..
rg..rggggr..
rg..rrrrrr..
rg..........
rg..........".Replace("\r", ""), Pixels(picture));
            }
        }

        // As the lines of a tree and the frame of what has the focus.
        [TestMethod]
        public void EachDotOfALineIsAPixel()
        {
            using (var picture = new Bitmap(12, 7))
            using (var graphics = Graphics.FromImage(picture))
            using (var pen = new Pen(Color.Red) { DashStyle = DashStyle.Dot })
            {
                graphics.Clear(Color.Black);
                graphics.DrawLine(pen, 0, 0, 11, 0);
                graphics.DrawLine(pen, 0, 2, 0, 6);
                graphics.DrawRectangle(pen, 2, 2, 8, 4);
                Assert.AreEqual(@"r.r.r.r.r.r.
............
r.r.r.r.r.r.
............
r.r.......r.
............
r.r.r.r.r.r.".Replace("\r", ""), Pixels(picture));
            }
        }

        // The forms keep the size of each letter by its font.
        [TestMethod]
        public void TwoFontsOfAKindAreEqual()
        {
            var font = new Font("Arial", 9, FontStyle.Bold);
            var same = new Font(new FontFamily("Arial"), 9, FontStyle.Bold);
            Assert.AreEqual(font, same);
            Assert.AreEqual(font.GetHashCode(), same.GetHashCode());
            foreach (var other in new[] { new Font("Arial", 9), new Font("Arial", 10, FontStyle.Bold), new Font("Ubuntu", 9, FontStyle.Bold), new Font("Arial", 9, FontStyle.Bold, GraphicsUnit.Pixel) })
                Assert.AreNotEqual(font, other);
        }

        // The HUD draws its letters so. Liberation Sans has its baseline at 0.905 of its size, as Arial does.
        [TestMethod]
        public void APathsTextHangsFromItsPoint()
        {
            using (var path = new GraphicsPath())
            {
                path.AddString("H", new FontFamily("Arial"), 0, 100, new PointF(0, 20), StringFormat.GenericTypographic);
                Assert.AreEqual(110.5, path.PathPoints.Max(p => p.Y), 1);
            }
        }

        // As on the buttons of a field for a number.
        [TestMethod]
        public void ASmallArrowIsATriangle()
        {
            using (var picture = new Bitmap(5, 4))
            using (var graphics = Graphics.FromImage(picture))
            {
                graphics.Clear(Color.Black);
                graphics.DrawPolygon(Pens.Red, new[] { new Point(1, 1), new Point(3, 1), new Point(2, 2) });
                Assert.AreEqual(@".....
.rrr.
..r..
.....".Replace("\r", ""), Pixels(picture));
            }
        }

        static string Pixels(Bitmap picture) => string.Join("\n", Enumerable.Range(0, picture.Height).Select(y =>
            string.Concat(Enumerable.Range(0, picture.Width).Select(x => picture.GetPixel(x, y).ToArgb())
                .Select(c => c == Color.Red.ToArgb() ? 'r' : c == Color.Lime.ToArgb() ? 'g' : c == Color.Black.ToArgb() ? '.' : '?'))));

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

        // Draws the text in white, and gives the box of what is drawn.
        static Rectangle Drawn(string text, RectangleF box, StringFormat format, FontStyle style = FontStyle.Regular)
        {
            using (var picture = new Bitmap(300, 200))
            using (var graphics = Graphics.FromImage(picture))
            using (var font = new Font("Liberation Sans", 8.25f, style))
            {
                graphics.DrawString(text, font, Brushes.White, box, format);
                int left = 300, top = 200, right = -1, bottom = -1;
                for (var y = 0; y < 200; y++)
                    for (var x = 0; x < 300; x++)
                        if (picture.GetPixel(x, y).A > 60)
                            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
            }
        }

        static readonly RectangleF box = new RectangleF(50, 60, 100, 60);

        [DataTestMethod]
        [DataRow(StringTrimming.None)]
        [DataRow(StringTrimming.EllipsisCharacter)]
        public void ATextIsInTheMiddle(StringTrimming trimming)
        {
            var drawn = Drawn("None", box, new StringFormat
                { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = trimming });
            Assert.IsTrue(Math.Abs(drawn.Left + drawn.Right - 200) <= 4 && Math.Abs(drawn.Top + drawn.Bottom - 180) <= 4, drawn.ToString());
        }

        [TestMethod]
        public void ATextIsAtTheFarEnd()
        {
            var drawn = Drawn("None", box, new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far });
            Assert.IsTrue(drawn.Right > 145 && drawn.Right <= 150 && drawn.Bottom > 112 && drawn.Bottom <= 120, drawn.ToString());
        }

        [TestMethod]
        public void ATextWrapsBetweenItsWords()
        {
            // each line is as full as it can be
            var words = Drawn("Enable mavlink signing to secure communication with the MAV", new RectangleF(50, 60, 190, 60), new StringFormat());
            Assert.IsTrue(words.Width > 150 && words.Right <= 240 && words.Height > 18 && words.Height < 30, words.ToString());
            var two = Drawn("Warning Manager", new RectangleF(50, 60, 60, 60), new StringFormat { Alignment = StringAlignment.Center });
            Assert.IsTrue(two.Left >= 50 && two.Right <= 110 && two.Height > 18, two.ToString());
            var one = Drawn("Warning Manager", new RectangleF(50, 60, 60, 60), new StringFormat(StringFormatFlags.NoWrap));
            Assert.IsTrue(one.Height < 15, one.ToString());
        }

        // These letters hang at the top of their line, and the dots stand at its foot.
        [TestMethod]
        public void ATextThatIsTooLongEndsInDots()
        {
            var words = string.Concat(Enumerable.Repeat("''''' ", 20));
            var line = new RectangleF(50, 60, 60, 20);
            var cut = Drawn(words, line, new StringFormat(StringFormatFlags.NoWrap));
            Assert.IsTrue(cut.Height < 6, cut.ToString());
            var dots = Drawn(words, line, new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter });
            Assert.IsTrue(dots.Height > 7 && dots.Right > 95 && dots.Right <= 110, dots.ToString());
            // more lines than fit: the last one that does ends in dots
            var lines = Drawn(words, new RectangleF(50, 60, 60, 30), new StringFormat { Trimming = StringTrimming.EllipsisCharacter });
            Assert.IsTrue(lines.Height > 20 && lines.Height < 25, lines.ToString());
        }

        [TestMethod]
        public void ATextKeepsItsIndentAndItsLine()
        {
            var plain = Drawn("Comass", box, new StringFormat());
            var indented = Drawn("   Comass", box, new StringFormat());
            Assert.IsTrue(indented.Left > plain.Left + 5, plain + " " + indented);
            var underlined = Drawn("Comass", box, new StringFormat(), FontStyle.Underline);
            Assert.IsTrue(underlined.Bottom > plain.Bottom, plain + " " + underlined);
        }

        // A size that was measured is often cut to whole pixels, and a text can end in a space.
        [DataTestMethod]
        [DataRow("Write Params", 0)]
        [DataRow("Battery Monitor ", 1)]
        public void ATextFitsIntoItsOwnSize(string text, int more)
        {
            using (var picture = new Bitmap(10, 10))
            using (var graphics = Graphics.FromImage(picture))
            using (var font = new Font("Liberation Sans", 8.25f))
            {
                var width = (int) graphics.MeasureString(text.Trim(), font).Width + more;
                Assert.AreEqual(font.Height, graphics.MeasureString(text, font, width).Height, width + " wide");
            }
        }

        // Labels of the designer often end in a line break.
        [DataTestMethod]
        [DataRow("Set the GPS order if required\r\n", 1)]
        [DataRow("Set the GPS order if required\n", 1)]
        [DataRow("Set the GPS order\nif required", 2)]
        [DataRow("Set the GPS order\n\n", 2)]
        public void ALineBreakAtTheEndIsNoLine(string text, int lines)
        {
            using (var picture = new Bitmap(10, 10))
            using (var graphics = Graphics.FromImage(picture))
            using (var font = new Font("Liberation Sans", 8.25f))
                Assert.AreEqual(lines * font.Height, graphics.MeasureString(text, font).Height);
        }
    }
}
