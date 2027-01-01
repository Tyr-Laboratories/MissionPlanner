using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;

namespace MissionPlannerLinux.Tests
{
    // The HUD, painted without a window, with the widest values that it gets.
    [TestClass]
    public class HudTests
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static FieldInfo Field(string name) => typeof(HUD).GetField(name, Hidden);

        [ClassInitialize]
        public static void Fonts(TestContext context) => PageTextTests.TakeTheirFonts();

        // Stands before the canvas and notes where each letter lies. The HUD draws a letter as a picture of its own.
        public class Canvas : DispatchProxy
        {
            public HUD Hud;
            public object Under;
            public readonly List<RectangleF> Letters = new List<RectangleF>();
            public readonly List<RectangleF> OutOfTheirArrow = new List<RectangleF>();
            public string Text = "";
            Matrix3x2 place = Matrix3x2.Identity;
            bool turned;
            // the black arrow for the speed or the altitude, and that its text has begun
            RectangleF? arrow;
            bool begun;

            protected override object Invoke(MethodInfo method, object[] with)
            {
                switch (method.Name)
                {
                    case "ResetTransform":
                        (place, turned) = (Matrix3x2.Identity, false);
                        if (begun)
                            (arrow, begun) = (null, false);
                        break;
                    case "TranslateTransform":
                        place = Matrix3x2.CreateTranslation(Convert.ToSingle(with[0]), Convert.ToSingle(with[1])) * place;
                        break;
                    case "RotateTransform":
                        place = Matrix3x2.CreateRotation(Convert.ToSingle(with[0]) * MathF.PI / 180) * place;
                        turned = true;
                        break;
                    case "DrawImage" when !turned && Path(with[0], out var written) is { PointCount: > 0 } letter:
                        // the numbers along the horizon turn with it, and the warnings lie over them
                        var at = new SizeF(Convert.ToSingle(with[1]), Convert.ToSingle(with[2]));
                        var box = Box(letter.PathPoints.Select(p => p + at));
                        // the heading's strip runs out at both sides, and its middle lies over it
                        if (box.Top <= Hud.Height / 14)
                            break;
                        Letters.Add(box);
                        Text += written;
                        begun = arrow != null;
                        if (begun && !arrow.Value.Contains(box))
                            OutOfTheirArrow.Add(box);
                        break;
                    case "FillPolygon" when ReferenceEquals(with[0], Brushes.Black):
                    case "FillRectangle" when ReferenceEquals(with[0], Brushes.Black):
                        // it covers the numbers of its scale
                        var corners = with[1] is RectangleF r ? new[] { r.Location, r.Location + r.Size } : ((Point[]) with[1]).Select(p => (PointF) p);
                        arrow = arrow is { } part ? RectangleF.Union(part, Box(corners)) : Box(corners);
                        Letters.RemoveAll(arrow.Value.IntersectsWith);
                        break;
                }

                return method.Invoke(Under, with);
            }

            RectangleF Box(IEnumerable<PointF> points)
            {
                var placed = points.Select(p => Vector2.Transform(new Vector2(p.X, p.Y), place)).ToArray();
                return RectangleF.FromLTRB(placed.Min(p => p.X), placed.Min(p => p.Y), placed.Max(p => p.X), placed.Max(p => p.Y));
            }

            System.Drawing.Drawing2D.GraphicsPath Path(object picture, out char written)
            {
                foreach (DictionaryEntry letter in (IDictionary) Field("charDict").GetValue(Hud))
                    if (ReferenceEquals(letter.Value.GetType().GetField("bitmap").GetValue(letter.Value), picture))
                    {
                        written = (((char, float, int)) letter.Key).Item1;
                        return (System.Drawing.Drawing2D.GraphicsPath) letter.Value.GetType().GetField("pth").GetValue(letter.Value);
                    }

                written = ' ';
                return null;
            }
        }

        [DataTestMethod]
        [DataRow(300, 225)]
        [DataRow(480, 360)]
        [DataRow(960, 720)]
        [DataRow(1850, 910)]
        public void NoTextOfTheHudLiesOverAnother(int width, int height)
        {
            var faults = new List<string>();
            foreach (var state in new[] { "disarmed", "armed", "failsafe" })
                foreach (var altitude in new[] { 12345, -123 })
                {
                    var hud = new HUD
                    {
                        Size = new Size(width, height), opengl = false, connected = true, alt = altitude, airspeed = 123.4f, groundspeed = 123.4f, altunit = "m", speedunit = "m/s",
                        distunit = "m", disttowp = 888, wpno = 88, mode = "QAUTOTUNE", linkqualitygcs = 100, datetime = new DateTime(2027, 1, 1, 20, 48, 58),
                        batterylevel = 48.88f, current = 88.8f, batteryremaining = 100, batterylevel2 = 48.88f, current2 = 88.8f, batteryremaining2 = 100,
                        gpsfix = 6, gpsfix2 = 6, status = state != "disarmed", failsafe = state == "failsafe", safetyactive = state == "disarmed",
                        message = state == "failsafe" ? "PreArm: Battery 1 below minimum arming voltage now" : "Bad AHRS"
                    };
                    hud.CustomItems["timeInAir"] = new HUD.Custom { Header = "Flight time: ", Item = typeof(MissionPlanner.CurrentState).GetProperty("timeInAir") };
                    HUD.Custom.src = new MissionPlanner.CurrentState { timeInAir = 40000 };
                    var paint = typeof(HUD).GetMethod("doPaint", Hidden);
                    paint.Invoke(hud, null);

                    var canvas = (Canvas) typeof(DispatchProxy).GetMethod("Create", 2, Type.EmptyTypes).MakeGenericMethod(Field("graphicsObjectGDIP").FieldType, typeof(Canvas)).Invoke(null, null);
                    (canvas.Hud, canvas.Under) = (hud, Field("graphicsObjectGDIP").GetValue(hud));
                    Field("graphicsObjectGDIP").SetValue(hud, canvas);
                    paint.Invoke(hud, null);
                    var name = width + "-" + state + (altitude < 0 ? "-low" : "");
                    hud.objBitmap.Save(System.IO.Path.Combine(Environment.GetEnvironmentVariable("PICTURES") ?? ".", "hud-" + name + ".png"));

                    var letters = canvas.Letters;
                    // spaces are not drawn
                    faults.AddRange(new[]
                    {
                        "123m/s", altitude + "m", "AS123.4m/s", "GS123.4m/s", "QAUTOTUNE", "888m>88", "100%20:48:58", "Bat148.88v88.8A100%", "Bat248.88v88.8A100%",
                        "GPS:rtkFixed", "GPS2:rtkFixed", "EKF", "Vibe", "Flighttime:11:06:40", hud.message.Replace(" ", ""), hud.status ? "ARMED" : "DISARMED",
                        hud.status ? "" : "NotReadytoArm", hud.safetyactive ? "SAFE" : "", hud.failsafe ? "FAILSAFE" : ""
                    }.Where(text => !canvas.Text.Contains(text)).Select(text => name + " has no " + text));
                    faults.AddRange(canvas.OutOfTheirArrow.Select(letter => name + " out of its arrow " + letter));
                    var all = new RectangleF(0, 0, width, height);
                    faults.AddRange(letters.Where(letter => !all.Contains(letter)).Select(letter => name + " outside " + letter));
                    for (var i = 0; i < letters.Count; i++)
                        for (var j = i + 1; j < letters.Count; j++)
                            if (letters[i].IntersectsWith(letters[j]))
                                faults.Add(name + " " + letters[i] + " over " + letters[j]);
                }

            Assert.AreEqual("", string.Join("\n", faults));
        }
    }
}
