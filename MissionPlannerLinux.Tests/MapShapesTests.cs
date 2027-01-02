using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.WindowsForms;
using GMap.NET.WindowsForms.Markers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // The polygons and routes of a map. Files with no-fly zones bring thousands, most of them far away.
    [TestClass]
    public class MapShapesTests
    {
        static readonly PointLatLng here = new PointLatLng(40, -100);

        Form form;
        myGMAP map;
        GMapOverlay shapes;

        [TestInitialize]
        public void Open()
        {
            App.Start();
            App.Do(() =>
            {
                form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(300, 200), ClientSize = new Size(900, 600) };
                map = new myGMAP { Dock = DockStyle.Fill, MinZoom = 1, MaxZoom = 20, DragButton = MouseButtons.Left, ShowCenter = false,
                    ScaleMode = ScaleModes.Fractional, MouseWheelZoomType = MouseWheelZoomType.MousePositionWithoutCenter };
                map.MapProvider = GMap.NET.MapProviders.GMapProviders.OpenStreetMap;
                form.Controls.Add(map);
                form.Show();
                map.Overlays.Add(shapes = new GMapOverlay("shapes"));
                map.Zoom = 15;
                map.Position = here;
            });
            App.Settle();
        }

        [TestCleanup]
        public void Close()
        {
            App.X("mouseup 1");
            App.Do(form.Close);
        }

        static IEnumerable<PointLatLng> Around(PointLatLng middle, double size, int points) => Enumerable.Range(0, points)
            .Select(i => 2 * Math.PI * i / points).Select(a => new PointLatLng(middle.Lat + size * Math.Sin(a), middle.Lng + size * Math.Cos(a)));

        static GMapPolygon Polygon(PointLatLng middle, double size) =>
            new GMapPolygon(Around(middle, size, 150).ToList(), "zone") { Fill = new SolidBrush(Color.Magenta), Stroke = new Pen(Color.Magenta, 1), IsHitTestVisible = true };

        static GMapRoute Route(PointLatLng middle, double size) =>
            new GMapRoute(Around(middle, size, 150).ToList(), "line") { Stroke = new Pen(Color.Lime, 9) };

        // A thousand of them, each computed for every place of the mouse that drags the map, hold up the whole page.
        [TestMethod]
        public void AShapeOutOfViewIsNotComputed()
        {
            var far = new PointLatLng(-30, 20);
            var (zone, line) = (Polygon(far, 0.002), Route(far, 0.004));
            (GPoint, GPoint) Computed() => App.Ask(() => (zone.LocalPoints[0], line.LocalPoints[0]));
            App.Do(() =>
            {
                shapes.Polygons.Add(zone);
                shapes.Routes.Add(line);
            });
            App.Settle();
            var before = Computed();
            App.Do(() => map.Position = new PointLatLng(here.Lat + 0.01, here.Lng));
            App.Do(() => map.Zoom = 14);
            App.Settle();
            Assert.AreEqual(before, Computed());
        }

        static bool Is(SKColor color, Point at)
        {
            using (var picture = App.Picture("shapes.png"))
                return picture.GetPixel(at.X, at.Y) == color;
        }

        // The place on the map where the shape's middle is, and what is drawn there and on its route
        void AssertShown(PointLatLng middle, GMapPolygon polygon, string when)
        {
            App.Settle();
            var (local, at, edge) = App.Ask(() =>
            {
                var place = map.FromLatLngToLocal(middle);
                var left = map.FromLatLngToLocal(new PointLatLng(middle.Lat, middle.Lng - 0.004));
                return (place, map.PointToScreen(new Point((int) place.X, (int) place.Y)), map.PointToScreen(new Point((int) left.X, (int) left.Y)));
            });
            App.Wait(() => Is(SKColors.Magenta, at) && Is(SKColors.Lime, edge), 10, when + ": the polygon or the route is not in its place");
            Assert.IsTrue(App.Ask(() => polygon.IsInsideLocal((int) (local.X - map.DrawnOffset.X), (int) (local.Y - map.DrawnOffset.Y))), when + ": the mouse finds it");
        }

        [TestMethod]
        public void AShapeThatComesIntoViewIsInItsPlace()
        {
            var there = new PointLatLng(41, -101);
            var zone = Polygon(there, 0.002);
            App.Do(() =>
            {
                shapes.Polygons.Add(zone);
                shapes.Routes.Add(Route(there, 0.004));
                map.Zoom = 13;
                map.Zoom = 15;
            });
            App.Settle();

            App.Do(() => map.Position = there);
            AssertShown(there, zone, "position");

            var found = App.Ask(() =>
            {
                map.Position = here;
                var middle = map.FromLatLngToLocal(here);
                return zone.IsInsideLocal((int) (middle.X - map.Core.renderOffset.X), (int) (middle.Y - map.Core.renderOffset.Y));
            });
            Assert.IsFalse(found, "the mouse finds it where it was");

            // some 11 km away, and a view is some 15 km high
            App.Do(() => map.Position = new PointLatLng(there.Lat + 0.1, there.Lng));
            App.Settle();
            App.Do(() => map.Zoom = 12);
            App.Settle();
            App.Do(() => map.Position = new PointLatLng(there.Lat + 0.03, there.Lng));
            AssertShown(there, zone, "zoom");

            // the map's own drag moves no position until its end
            App.Do(() =>
            {
                map.Zoom = 15;
                map.Position = new PointLatLng(there.Lat + 0.014, there.Lng);
            });
            App.Settle();
            var from = App.Ask(() => map.PointToScreen(new Point(450, 500)));
            App.X($"mousemove {from.X} {from.Y} mousedown 1 mousemove {from.X} {from.Y - 100} sleep 0.1 mousemove {from.X} {from.Y - 250} sleep 0.1 mousemove {from.X} {from.Y - 400}");
            AssertShown(there, zone, "drag");
            App.X("mouseup 1");
            AssertShown(there, zone, "dragged");
        }

        // As the program does with a mission, a fence, the no-fly zones and the track of a log
        [TestMethod]
        public void AnOverlayThatIsFilledBeforeItIsOnTheMapIsSeen()
        {
            var zone = Polygon(here, 0.002);
            App.Do(() =>
            {
                var filled = new GMapOverlay("filled");
                filled.Polygons.Add(zone);
                filled.Routes.Add(Route(here, 0.004));
                map.Overlays.Add(filled);
                filled.ForceUpdate();
                map.Invalidate();
            });
            AssertShown(here, zone, "filled");
        }

        // Between two steps the map is stretched from the place where it was dragged to.
        [TestMethod]
        public void AShapeIsSeenBetweenTwoStepsOfTheZoom()
        {
            App.Do(() =>
            {
                map.Zoom = 15.9;
                map.Offset(900, 0);
                shapes.Routes.Add(Route(map.FromLocalToLatLng(780, 300), 0.0005));
            });
            App.Settle();
            var at = App.Ask(() => map.PointToScreen(new Point(780, 300)));
            App.Wait(() =>
            {
                using (var picture = App.Picture("shapes-step.png"))
                    return Enumerable.Range(5, 60).Any(x => picture.GetPixel(at.X - x, at.Y) == SKColors.Lime);
            }, 10, "the route is not seen");
        }

        // A map that is turned, and dragged as the right button does on the pages: its tiles, a shape that was in view and
        // one that comes into view go with the mouse, and the mouse finds them where they are seen.
        [DataTestMethod]
        [DataRow(0, 15)]
        [DataRow(90, 15)]
        [DataRow(180, 15)]
        [DataRow(30, 15)]
        [DataRow(0, 15.9)]
        [DataRow(180, 15.9)]
        public void ATurnedMapGoesWithTheMouse(int bearing, double zoom)
        {
            GMapPolygon zone = Polygon(here, 0.0005), coming = null;
            GMapMarker marker = null;
            App.Do(() =>
            {
                map.Bearing = bearing;
                map.Zoom = zoom;
                shapes.Markers.Add(marker = new GMarkerGoogle(map.FromLocalToLatLng(300, 400), GMarkerGoogleType.green));
                var there = map.FromLocalToLatLng(-100, 250);
                shapes.Polygons.Add(zone);
                shapes.Polygons.Add(coming = Polygon(there, 0.0005));
                shapes.Routes.Add(Route(here, 0.0015));
            });
            App.Settle();
            var from = App.Ask(() => map.PointToScreen(new Point(450, 300)));
            // the red texts and white edges of the tiles in a part of the map. Without tiles all of it is grey
            Point[] Drawn(SKBitmap picture, int x, int y)
            {
                var found = Enumerable.Range(0, 300 * 200).Select(i => new Point(from.X + x + i % 300, from.Y + y + i / 300))
                    .Where(at => picture.GetPixel(at.X, at.Y).Red > 90).ToArray();
                return found.Length < 300 * 200 / 2 ? found : new Point[0];
            }

            App.Wait(() =>
            {
                using (var picture = App.Picture("turned-before.png"))
                    return Drawn(picture, -380, -280).Length > 100;
            }, 10, "no tiles");
            using (var before = App.Picture("turned-before.png"))
            {
                App.X($"mousemove {from.X} {from.Y} mousedown 1 mousemove {from.X + 100} {from.Y} sleep 0.1 mousemove {from.X + 250} {from.Y + 50}");
                foreach (var when in new[] { "dragged", "released" })
                {
                    App.Settle();
                    App.Wait(() => Is(SKColors.Magenta, new Point(from.X + 250, from.Y + 50)), 10, when + ": the polygon");
                    using (var after = App.Picture("turned-" + when + ".png"))
                    {
                        Assert.IsTrue(Enumerable.Range(20, 60).Any(x => after.GetPixel(from.X + 250 - x, from.Y + 50) == SKColors.Lime), when + ": the route");
                        // it was 550 to the left of the middle and 50 above it
                        Assert.AreEqual(SKColors.Magenta, after.GetPixel(from.X - 300, from.Y), when + ": the polygon that came");
                        // the tiles, to a pixel
                        var now = Drawn(after, -380 + 250, -280 + 50).ToHashSet();
                        var drawn = Drawn(before, -379, -279).Where(at => at.X < from.X - 82 && at.Y < from.Y - 82).ToArray();
                        var there = drawn.Count(at => Enumerable.Range(0, 9).Any(i => now.Contains(new Point(at.X + 249 + i % 3, at.Y + 49 + i / 3))));
                        Assert.IsTrue(drawn.Length > 100 && there > drawn.Length * 0.95, when + ": the tiles, " + there + " of " + drawn.Length);
                    }
                    if (when == "dragged")
                        App.X("mouseup 1");
                }
                App.X($"mousemove {from.X + 100} {from.Y + 200} mousemove {from.X - 300} {from.Y}");
                App.Wait(() => coming.IsMouseOver && !zone.IsMouseOver, 5, "the mouse does not find it");
                // its point is at its lower end
                App.X($"mousemove {from.X + 100} {from.Y + 200} mousemove {from.X + 100} {from.Y + 140}");
                App.Wait(() => marker.IsMouseOver, 5, "the mouse does not find the marker");
            }
        }

        // What is under the mouse stays there.
        [DataTestMethod]
        [DataRow(0)]
        [DataRow(90)]
        [DataRow(180)]
        public void TheWheelZoomsATurnedMapWhereTheMouseIs(int bearing)
        {
            var place = App.Ask(() =>
            {
                map.Bearing = bearing;
                var under = map.FromLocalToLatLng(200, 150);
                shapes.Polygons.Add(Polygon(under, 0.0005));
                return under;
            });
            App.Settle();
            var at = App.Ask(() => map.PointToScreen(new Point(200, 150)));
            App.X($"mousemove {at.X + 50} {at.Y} mousemove {at.X} {at.Y} click 4");
            App.Settle();
            Assert.AreEqual(16, App.Ask(() => map.Zoom));
            var now = App.Ask(() => map.FromLatLngToLocal(place));
            Assert.IsTrue(Math.Abs(now.X - 200) <= 2 && Math.Abs(now.Y - 150) <= 2, now + " in place of 200, 150");
            App.Wait(() => Is(SKColors.Magenta, at), 10, "the polygon is not under the mouse");
        }

        // A map that is turned shows places beside the view that it has with north up.
        [TestMethod]
        public void AShapeInTheCornerOfATurnedMapIsSeen()
        {
            // four times as wide as high. 400 pixels above the middle, and the view ends after 112
            App.Do(() => form.ClientSize = new Size(900, 225));
            App.Settle();
            var above = App.Ask(() => map.FromLocalToLatLng(450, 112 - 400));
            App.Do(() =>
            {
                shapes.Polygons.Add(Polygon(above, 0.0005));
                shapes.Routes.Add(Route(above, 0.0015));
                map.Bearing = 90;
            });
            App.Settle();
            // north is on the left now
            var left = App.Ask(() => map.PointToScreen(new Point(50, 112)));
            App.Wait(() => Is(SKColors.Magenta, left), 10, "the polygon is not seen");
            using (var picture = App.Picture("shapes-turned.png"))
            {
                Assert.IsTrue(Enumerable.Range(20, 30).Any(x => picture.GetPixel(left.X + x, left.Y) == SKColors.Lime), "the route");
                // the tiles are turned too: with no network they are blue, and a map without any is grey
                Assert.IsTrue(picture.GetPixel(left.X + 400, left.Y + 37) is { Red: < 50, Blue: > 100 }, "the map");
            }
        }
    }
}
