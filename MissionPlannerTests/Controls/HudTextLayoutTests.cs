using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;

namespace MissionPlannerTests.Controls
{
    [TestClass]
    public class HudTextLayoutTests
    {
        [TestMethod]
        public void WarningsKeepTheirSizeOnALargeHud()
        {
            Assert.AreEqual(20, HudTextLayout.ArmedSize(10, false));
            Assert.AreEqual(30, HudTextLayout.ArmedSize(10, true));
            Assert.AreEqual(30, HudTextLayout.FailsafeSize(10));
            Assert.AreEqual(43, HudTextLayout.ArmedSize(33, false));
            Assert.AreEqual(53, HudTextLayout.ArmedSize(33, true));
            Assert.AreEqual(53, HudTextLayout.FailsafeSize(33));
        }

        [TestMethod]
        public void WarningsShrinkWithASmallHud()
        {
            Assert.AreEqual(14, HudTextLayout.ArmedSize(7, false));
            Assert.AreEqual(21, HudTextLayout.ArmedSize(7, true));
            Assert.AreEqual(21, HudTextLayout.FailsafeSize(7));
        }

        [TestMethod]
        public void WarningsWithRoomStayWhereTheyAre()
        {
            CollectionAssert.AreEqual(new[] { -160f, -90f, 160f },
                HudTextLayout.Stack(new[] { -160f, -90f, 160f }, new[] { 60f, 70f, 40f }));
        }

        [TestMethod]
        public void AWarningStartsWhereTheOneBeforeItEnds()
        {
            CollectionAssert.AreEqual(new[] { -36f, -15f, 17f },
                HudTextLayout.Stack(new[] { -36f, -22f, 10f }, new[] { 21f, 32f, 20f }));
        }

        // The texts at the bottom of a HUD, as HUD.cs has them: a letter is drawn 5 higher than its size, with the longest values that they can have.
        static List<HudText> Texts(float width, float height, bool longest)
        {
            var font = (int) height / 30;
            var tape = height * 0.75f;
            var lower = height - (font + font / 3 + 2) - font / 3 - 4;
            var upper = lower - (font + font / 3 + 2);
            var texts = new List<HudText>();
            Action<string, string, float, float, float, bool, int> add = (id, text, size, x, y, right, row) =>
                texts.Add(new HudText
                {
                    Id = id, Size = new SizeF(text.Length * ((size + 5) * 0.55f + 2), size + 5), Today = new PointF(x, y), Right = right, Row = row
                });
            add("gps", longest ? "GPS: RTK Fixed" : "GPS: 3D", font, width - 13 * font, lower, true, 0);
            add("vibe", "Vibe", font + 2, width - 18 * font, lower, true, 0);
            add("ekf", "EKF", font + 2, width - 23 * font, lower, true, 0);
            add("battery", longest ? "Bat1 100.00v 100.0 A 100%" : "Bat1 12v", font, font, longest ? upper : lower, false, 1);
            if (longest)
            {
                add("battery2", "Bat2 100.00v 100.0 A 100%", font, font, lower, false, 1);
                add("gps2", "GPS2: RTK Fixed", font, width - 13 * font, upper, true, 1);
            }
            add("prearm", longest ? "Not Ready to Arm" : "Ready", font + 2, width - 26 * font, upper - 4, true, 1);
            add("groundspeed", longest ? "GS 100.0m/s" : "GS 9", font, 1, tape + font + 12, false, 2);
            add("distance", longest ? "99999m>99" : "1m>1", font, width - 60, tape + font + 12, true, 2);
            add("airspeed", longest ? "AS 100.0m/s" : "AS 9", font, 1, tape + 5, false, 3);
            add("mode", longest ? "Loiter to QLand" : "RTL", font, width - 60, tape + 5, true, 3);
            return texts;
        }

        static bool Apart(IList<RectangleF> places)
        {
            for (var i = 0; i < places.Count; i++)
                for (var j = i + 1; j < places.Count; j++)
                {
                    var shared = RectangleF.Intersect(places[i], places[j]);
                    if (shared.Width > 0.01 && shared.Height > 0.01)
                        return false;
                }
            return true;
        }

        [TestMethod]
        public void NoTextLiesOverAnotherAtAnySize()
        {
            for (var width = 240; width <= 1920; width += 40)
                foreach (var shape in new[] { 0.6f, 0.75f, 1f })
                {
                    var height = width * shape;
                    var font = (int) height / 30;
                    if (font < 6)
                        continue;
                    var texts = Texts(width, height, true);
                    RectangleF[] places;
                    var factor = HudTextLayout.Place(texts, new RectangleF(0, height * 0.75f, width, height * 0.25f), 11f / (font + 5), out places);
                    var at = width + " x " + height;
                    Assert.AreEqual(texts.Count, places.Length, at);
                    Assert.IsTrue(Apart(places), at);
                    Assert.IsTrue(places.All(p => p.Left >= 0 && p.Right <= width + 0.01 && p.Top >= (font < 10 ? 0 : height * 0.75f) - 0.01 && p.Bottom <= height + 0.01), at);
                    Assert.IsTrue(factor >= 11f / (font + 5) - 0.001 && factor <= 1, at + ": " + factor);
                }
        }

        [TestMethod]
        public void TextsThatAreApartStayWhereTheyAre()
        {
            var texts = new List<HudText>
            {
                new HudText { Id = "gps", Size = new SizeF(60, 14), Today = new PointF(330, 280), Right = true, Row = 0 },
                new HudText { Id = "battery", Size = new SizeF(150, 14), Today = new PointF(10, 280), Row = 0 },
                new HudText { Id = "mode", Size = new SizeF(30, 14), Today = new PointF(350, 240), Right = true, Row = 2 }
            };
            RectangleF[] places;
            Assert.AreEqual(1f, HudTextLayout.Place(texts, new RectangleF(0, 225, 400, 75), 0.6f, out places));
            for (var i = 0; i < texts.Count; i++)
                Assert.AreEqual(new RectangleF(texts[i].Today, texts[i].Size), places[i]);
        }

        [TestMethod]
        public void ALongBatteryTextGoesUpARow()
        {
            var texts = new List<HudText>
            {
                new HudText { Id = "gps", Size = new SizeF(80, 14), Today = new PointF(200, 280), Right = true, Row = 0 },
                new HudText { Id = "battery", Size = new SizeF(230, 14), Today = new PointF(10, 280), Row = 0 }
            };
            RectangleF[] places;
            Assert.AreEqual(1f, HudTextLayout.Place(texts, new RectangleF(0, 225, 300, 75), 0.6f, out places));
            Assert.AreEqual(300, places[0].Right, 0.01);
            Assert.AreEqual(300 - 14, places[0].Top, 0.01);
            Assert.AreEqual(300 - 28, places[1].Top, 0.01);
        }

        // A HUD as wide as the ground station's, with a value that grows and shrinks in flight.
        static RectangleF[] Flight(float battery, float gps, bool prearm)
        {
            var texts = new List<HudText>
            {
                new HudText { Id = "gps", Size = new SizeF(gps, 12), Widest = 90, Today = new PointF(207, 205), Right = true, Row = 0 },
                new HudText { Id = "ekf", Size = new SizeF(26, 14), Today = new PointF(137, 205), Right = true, Row = 0 },
                new HudText { Id = "battery", Size = new SizeF(battery, 12), Widest = 160, Today = new PointF(7, 205), Row = 1 },
                new HudText { Id = "speed", Size = new SizeF(60, 12), Today = new PointF(1, 170), Row = 2 }
            };
            // Armed, it is empty and keeps its room.
            texts.Add(new HudText { Id = "prearm", Size = new SizeF(prearm ? 115 : 0, 14), Widest = 115, Today = new PointF(116, 190), Right = true, Row = 1 });
            RectangleF[] places;
            HudTextLayout.Place(texts, new RectangleF(1, 165, 294, 55), 0.9f, out places);
            return places;
        }

        [TestMethod]
        public void AValueThatChangesMovesNoOtherText()
        {
            var full = Flight(160, 90, true);
            foreach (var other in new[] { Flight(90, 90, true), Flight(160, 60, true), Flight(90, 60, false) })
            {
                Assert.AreEqual(full[1], other[1], "ekf");
                Assert.AreEqual(full[2].Location, other[2].Location, "battery");
                Assert.AreEqual(full[3], other[3], "speed");
            }
        }

        [TestMethod]
        public void AShortTextOnTheRightEndsWhereALongOneDoes()
        {
            Assert.AreEqual(Flight(160, 90, true)[0].Right, Flight(160, 60, true)[0].Right);
        }

        // The ground station's HUD: 298 x 220, a font of 7, and 55 pixels below the scales.
        [TestMethod]
        public void FourRowsFitAtFullSizeInAHudOf300Pixels()
        {
            Func<string, float, float, bool, int, HudText> text = (id, width, height, right, row) =>
                new HudText { Id = id, Size = new SizeF(width, height), Today = new PointF(1, 205), Right = right, Row = row };
            var texts = new List<HudText>
            {
                text("gps", 90, 12, true, 0), text("vibe", 30, 14, true, 0), text("ekf", 28, 14, true, 0),
                text("battery", 163, 12, false, 1), text("prearm", 115, 14, true, 1),
                text("airspeed", 77, 12, false, 3), text("groundspeed", 79, 12, false, 2),
                text("mode", 92, 12, true, 3), text("distance", 61, 12, true, 2)
            };
            RectangleF[] places;
            Assert.AreEqual(1f, HudTextLayout.Place(texts, new RectangleF(1, 165, 294, 55), 0.9f, out places));
            Assert.IsTrue(Apart(places));
            CollectionAssert.AreEqual(new[] { 206f, 206f, 206f, 192f, 192f, 168f, 180f, 168f, 180f }, places.Select(p => p.Y).ToArray());
            Assert.AreEqual(1f, places[5].X);
            Assert.AreEqual(1f, places[6].X);
            Assert.AreEqual(295f, places[7].Right);
        }

        // A HUD of 1300 x 975, as HUD.cs measures and places its texts there.
        static List<HudText> Large(string mode)
        {
            Func<string, string, string, float, float, float, bool, int, HudText> text = (id, value, widest, size, x, y, right, row) =>
                new HudText
                {
                    Id = id, Size = new SizeF(value.Length * ((size + 5) * 0.55f + 2), size + 5),
                    Widest = widest.Length * ((size + 5) * 0.55f + 2), Today = new PointF(x, y), Right = right, Row = row
                };
            return new List<HudText>
            {
                text("gps", "GPS: 3D Fix", "GPS: rtk Fixed", 32, 1300 - 13 * 32, 917, true, 0),
                text("vibe", "Vibe", "", 34, 1300 - 18 * 32, 917, true, 0),
                text("ekf", "EKF", "", 34, 1300 - 23 * 32, 917, true, 0),
                text("battery", "Bat1 52.71v 0.4 A 84%", "Bat1 88.88v 88.8 A 100%", 32, 32, 917, false, 1),
                text("prearm", "Ready to Arm", "Not Ready to Arm", 34, 1300 - 24 * 32, 869, true, 1),
                text("airspeed", "AS 20.1m/s", "AS 88.8m/s", 32, 1, 736, false, 3),
                text("groundspeed", "GS 21.4m/s", "GS 88.8m/s", 32, 1, 775, false, 2),
                text("mode", mode, "QAUTOTUNE", 32, 1140, 736, true, 3),
                text("distance", "120m>4", "888m>88", 32, 1140, 775, true, 2)
            };
        }

        [TestMethod]
        public void ALargeHudKeepsTodaysPlaces()
        {
            var texts = Large("Auto");
            RectangleF[] places;
            Assert.AreEqual(1f, HudTextLayout.Place(texts, new RectangleF(1, 730, 1296, 245), 0.3f, out places));
            for (var i = 0; i < texts.Count; i++)
                Assert.AreEqual(texts[i].Today, places[i].Location, texts[i].Id);
        }

        [TestMethod]
        public void ALongTextAtTheRightOfALargeHudMovesInsideAlone()
        {
            var texts = Large("QAUTOTUNE");
            RectangleF[] places;
            HudTextLayout.Place(texts, new RectangleF(1, 730, 1296, 245), 0.3f, out places);
            for (var i = 0; i < texts.Count; i++)
                if (texts[i].Id == "mode")
                    Assert.AreEqual(new PointF(1297 - texts[i].Size.Width, 736), places[i].Location);
                else
                    Assert.AreEqual(texts[i].Today, places[i].Location, texts[i].Id);
        }

        [TestMethod]
        public void ALongMessageGetsMoreLines()
        {
            Func<string, float> width = text => text.Length * 8;
            CollectionAssert.AreEqual(new[] { "PreArm: short" }, HudTextLayout.Lines("PreArm: short", 200, width));
            CollectionAssert.AreEqual(new[] { "PreArm: Battery 1 low", "voltage failsafe is set", "too high" },
                HudTextLayout.Lines("PreArm: Battery 1 low voltage failsafe is set too high", 190, width));
            CollectionAssert.AreEqual(new[] { "Averyveryverylongwordwithoutaspace" },
                HudTextLayout.Lines("Averyveryverylongwordwithoutaspace", 100, width));
        }

        [TestMethod]
        public void AHudWithoutRoomStillHasEveryText()
        {
            foreach (var size in new[] { new SizeF(30, 30), new SizeF(1, 1), new SizeF(0, 0), new SizeF(1900, 60) })
            {
                var texts = Texts(size.Width, size.Height, true);
                RectangleF[] places;
                HudTextLayout.Place(texts, new RectangleF(0, size.Height * 0.75f, size.Width, size.Height * 0.25f), 1, out places);
                Assert.AreEqual(texts.Count, places.Length);
            }
        }
    }
}
