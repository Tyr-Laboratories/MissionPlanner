using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using GMap.NET;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.GCSViews;
using MissionPlanner.Maps;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // The Plan page with a folder that stands in for the user's drives.
    [TestClass]
    public class OfflineMapsPageTests
    {
        static readonly string drives = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;

        // A map of the world down to zoom 3, or of its eastern half.
        static void Map(string drive, string source, SKColor colour, bool east = false, bool layer = false)
        {
            byte[] picture;
            using (var bitmap = new SKBitmap(256, 256))
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = colour, StrokeWidth = 20 })
            {
                canvas.Clear(layer ? SKColors.Transparent : colour);
                if (layer)
                    canvas.DrawLine(0, 128, 256, 128, paint);
                using (var image = SKImage.FromBitmap(bitmap))
                    picture = image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
            }

            var folder = Directory.CreateDirectory(Path.Combine(drives, drive, "Maps", source)).FullName;
            var area = east ? RectLatLng.FromLTRB(0, 85, 180, -85) : RectLatLng.FromLTRB(-180, 85, 180, -85);
            var map = new MBTilesWriter(folder + "/area.mbtiles", source, null, area, layer, source + "'s credit");
            for (var zoom = 0; zoom <= 3; zoom++)
                for (var x = east ? (1 << zoom) / 2 : 0; x < 1 << zoom; x++)
                    for (var y = 0; y < 1 << zoom; y++)
                        map.Add(zoom, x, y, picture);
            map.Finish();
        }

        static string[] Sources() => App.Ask(() => FlightPlanner.instance.Controls.Find("pnl_sources", true).Single().Controls.Cast<Control>()
            .Select(c => c is CheckBox box ? box.Text + " " + box.Checked : c.Text).ToArray());

        // What the map shows 300 pixels to the west and to the east of its middle, and whether the layer's lines are on it.
        static (SKColor, SKColor, bool) Seen(string name)
        {
            Thread.Sleep(1500);
            var at = App.Ask(() => FlightPlanner.instance.MainMap.PointToScreen(new System.Drawing.Point(
                FlightPlanner.instance.MainMap.Width / 2, FlightPlanner.instance.MainMap.Height / 2)));
            using (var picture = App.Picture(name))
                return (picture.GetPixel(at.X - 300, at.Y + 30), picture.GetPixel(at.X + 300, at.Y + 30),
                    Enumerable.Range(0, 300).Any(y => picture.GetPixel(at.X + 300, at.Y + y) == SKColors.Red));
        }

        [TestMethod]
        public void TheMapsOfADriveAreSeen()
        {
            Program.Prepare();
            Map("STICK", "Blue map", SKColors.Blue);
            Map("STICK", "Green & east", SKColors.Lime, true);
            Map("STICK", "Rivers", SKColors.Red, layer: true);
            Directory.CreateDirectory(drives + "/STICK/Maps/Empty");
            App.Start("<OfflineMapDrives>" + drives + "</OfflineMapDrives>");
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
            App.Wait(() => Sources().Length == 3, 10, "the sources are not listed");
            Assert.AreEqual("Rivers True, Blue map True, Green && east True", string.Join(", ", Sources()));
            Assert.AreEqual((SKColors.Blue, SKColors.Blue, true), Seen("offline-maps.png"));

            // the upper one of the two full maps is taken away
            var box = App.Ask(() => (CheckBox) FlightPlanner.instance.Controls.Find("pnl_sources", true).Single().Controls[1]);
            App.X("mousemove " + App.Middle(box) + " click 1");
            var (west, east, rivers) = Seen("offline-maps-east.png");
            Assert.AreNotEqual(SKColors.Blue, west);
            Assert.AreEqual((SKColors.Lime, true), (east, rivers));

            // a second drive is put in, and the first one is pulled out
            Map("SECOND", "Later", SKColors.Yellow);
            App.Wait(() => Sources().Contains("Later True"), 10, "the second drive is not seen");
            Directory.Delete(drives + "/STICK", true);
            App.Wait(() => Sources().Length == 1, 10, "the first drive does not go");
            Assert.AreEqual((SKColors.Yellow, SKColors.Yellow, false), Seen("offline-maps-later.png"));
            Directory.Delete(drives + "/SECOND", true);
            App.Wait(() => Sources().Single() == "No USB drive detected", 10, "the second drive does not go");
        }
    }
}
