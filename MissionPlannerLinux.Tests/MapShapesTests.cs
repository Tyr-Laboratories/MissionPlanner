using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.WindowsForms;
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
                map = new myGMAP { Dock = DockStyle.Fill, MinZoom = 1, MaxZoom = 20, DragButton = MouseButtons.Left, ShowCenter = false, ScaleMode = ScaleModes.Fractional };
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
        public void Close() => App.Do(form.Close);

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

        // The place on the map where the shape's middle is, and what is drawn there and on its route
        void AssertShown(PointLatLng middle, GMapPolygon polygon, string when)
        {
            App.Settle();
            var (at, edge, inside) = App.Ask(() =>
            {
                var local = map.FromLatLngToLocal(middle);
                var left = map.FromLatLngToLocal(new PointLatLng(middle.Lat, middle.Lng - 0.004));
                return (map.PointToScreen(new Point((int) local.X, (int) local.Y)), map.PointToScreen(new Point((int) left.X, (int) left.Y)),
                    polygon.IsInsideLocal((int) (local.X - map.Core.renderOffset.X), (int) (local.Y - map.Core.renderOffset.Y)));
            });
            using (var picture = App.Picture("shapes-" + when + ".png"))
            {
                Assert.AreEqual(SKColors.Magenta, picture.GetPixel(at.X, at.Y), when + ": the polygon");
                Assert.AreEqual(SKColors.Lime, picture.GetPixel(edge.X, edge.Y), when + ": the route");
            }
            Assert.IsTrue(inside, when + ": the mouse finds it");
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
            try
            {
                AssertShown(there, zone, "drag");
            }
            finally
            {
                App.X("mouseup 1");
            }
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
            using (var picture = App.Picture("shapes-step.png"))
                Assert.IsTrue(Enumerable.Range(5, 60).Any(x => picture.GetPixel(at.X - x, at.Y) == SKColors.Lime));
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
            using (var picture = App.Picture("shapes-turned.png"))
            {
                Assert.AreEqual(SKColors.Magenta, picture.GetPixel(left.X, left.Y), "the polygon");
                Assert.IsTrue(Enumerable.Range(20, 30).Any(x => picture.GetPixel(left.X + x, left.Y) == SKColors.Lime), "the route");
                // the tiles are turned too: with no network they are blue, and a map without any is grey
                Assert.IsTrue(picture.GetPixel(left.X + 400, left.Y + 37) is { Red: < 50, Blue: > 100 }, "the map");
            }
        }
    }
}
