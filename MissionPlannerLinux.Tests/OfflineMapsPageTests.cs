using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using GMap.NET;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.GCSViews;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // The Plan page with a folder that stands in for the user's drives.
    [TestClass]
    public class OfflineMapsPageTests
    {
        static readonly string drives = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;

        [TestInitialize]
        public void Start()
        {
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Program).TypeHandle);
            App.Start("<OfflineMapDrives>" + drives + "</OfflineMapDrives>");
            App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
        }

        static byte[] Tile(SKColor colour, bool layer = false)
        {
            using (var bitmap = new SKBitmap(256, 256))
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = colour, StrokeWidth = 20 })
            {
                canvas.Clear(layer ? SKColors.Transparent : colour);
                if (layer)
                    canvas.DrawLine(0, 128, 256, 128, paint);
                using (var image = SKImage.FromBitmap(bitmap))
                    return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
            }
        }

        // A map of the world down to zoom 3, or of its eastern half.
        static void Map(string drive, string source, SKColor colour, bool east = false, bool layer = false)
        {
            var picture = Tile(colour, layer);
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

        // Waits until the map shows these colours 300 pixels to the west and to the east of its middle, and the layer's
        // lines or none.
        static void Shows(SKColor west, SKColor east, bool lines, string name)
        {
            var at = App.Ask(() => FlightPlanner.instance.MainMap.PointToScreen(new System.Drawing.Point(
                FlightPlanner.instance.MainMap.Width / 2, FlightPlanner.instance.MainMap.Height / 2)));
            App.Wait(() =>
            {
                using (var picture = App.Picture(name))
                    return (picture.GetPixel(at.X - 300, at.Y + 30), picture.GetPixel(at.X + 300, at.Y + 30),
                        Enumerable.Range(0, 300).Any(y => picture.GetPixel(at.X + 300, at.Y + y) == SKColors.Red)) == (west, east, lines);
            }, 15, name);
        }

        // where there is no map
        static readonly SKColor empty = new SKColor(0xF5, 0xF5, 0xF5);

        [TestMethod]
        public void TheMapsOfADriveAreSeen()
        {
            Map("STICK", "Blue map", SKColors.Blue);
            Map("STICK", "Green & east", SKColors.Lime, true);
            Map("STICK", "Rivers", SKColors.Red, layer: true);
            Directory.CreateDirectory(drives + "/STICK/Maps/Empty");
            App.Wait(() => Sources().Length == 3, 10, "the sources are not listed");
            Assert.AreEqual("Rivers True, Blue map True, Green && east True", string.Join(", ", Sources()));
            Shows(SKColors.Blue, SKColors.Blue, true, "offline-maps.png");

            // the upper one of the two full maps is taken away
            var box = App.Ask(() => (CheckBox) FlightPlanner.instance.Controls.Find("pnl_sources", true).Single().Controls[1]);
            App.X("mousemove " + App.Middle(box) + " click 1");
            Shows(empty, SKColors.Lime, true, "offline-maps-east.png");

            // a second drive is put in, and the first one is pulled out
            Map("SECOND", "Later", SKColors.Yellow);
            App.Wait(() => Sources().Contains("Later True"), 10, "the second drive is not seen");
            Directory.Delete(drives + "/STICK", true);
            App.Wait(() => Sources().Length == 1, 10, "the first drive does not go");
            Shows(SKColors.Yellow, SKColors.Yellow, false, "offline-maps-later.png");
            Directory.Delete(drives + "/SECOND", true);
            App.Wait(() => Sources().Single() == "No USB drive detected", 10, "the second drive does not go");
        }

        static Form Dialog() => Application.OpenForms.Cast<Form>().ToArray().LastOrDefault(form => form.Modal && form.Visible);

        // From the page, as a user does it: an area, the zooms, the windows that count, the terrain, and the message.
        [TestMethod]
        public void PrefetchSavesAMapAndItsTerrain()
        {
            Directory.CreateDirectory(drives + "/FETCH");
            var server = new HttpListener();
            server.Prefixes.Add("http://127.0.0.1:18200/");
            server.Start();
            var tile = Tile(SKColors.Orange);
            Task.Run(() =>
            {
                while (server.IsListening)
                {
                    var call = server.GetContext();
                    call.Response.OutputStream.Write(tile);
                    call.Response.Close();
                }
            });
            var heights = Enumerable.Repeat(new byte[] { 1, 0xF4 }, 1201 * 1201).SelectMany(height => height).ToArray();
            Directory.CreateDirectory(srtm.datadirectory);
            File.WriteAllBytes(srtm.datadirectory + "/N47E008.hgt", heights);
            try
            {
                App.Do(() =>
                {
                    GMaps.Instance.Mode = AccessMode.ServerAndCache;
                    CustomMapServer.Use("http://127.0.0.1:18200/{z}/{x}/{y}");
                    FlightPlanner.instance.Controls.Find("panel3", true).Single().Controls.OfType<RadioButton>()
                        .Single(choice => choice.Text == "Online maps").Checked = true;
                    FlightPlanner.instance.comboBoxMapType.Text = CustomMapServer.Instance.Name;
                    FlightPlanner.instance.MainMap.SelectedArea = RectLatLng.FromLTRB(8.2, 47.8, 8.6, 47.4);
                });
                Assert.AreEqual(CustomMapServer.Instance, App.Ask(() => FlightPlanner.instance.MainMap.MapProvider));
                MainV2.instance.BeginInvoke((System.Action) (() => FlightPlanner.instance.prefetchToolStripMenuItem_Click(null, null)));
                App.Wait(() => Dialog() is TilePrefetcherMenu, 10, "no choice of the zooms");
                var zooms = Dialog();
                App.Do(() =>
                {
                    ((NumericUpDown) zooms.Controls.Find("numericUpDownMinZoom", true).Single()).Value = 7;
                    ((NumericUpDown) zooms.Controls.Find("numericUpDownMaxZoom", true).Single()).Value = 10;
                });
                App.Settle();
                App.Picture("prefetch-zooms.png").Dispose();
                App.X("mousemove " + App.Middle(zooms.Controls.Find("buttonOk", true).Single()) + " click 1");
                App.Wait(() => Dialog() is { } form && form.Text == "Prefetch" && form.Controls.Cast<Control>().Any(c => c.Text.Contains("USB drive.")), 40, "no message at the end");
                App.Settle();
                App.Picture("prefetch-done.png").Dispose();
                var said = App.Ask(() => string.Join(" ", Dialog().Controls.Cast<Control>().Select(c => c.Text)));
                StringAssert.Contains(said, "14 of 14 pictures are on the USB drive. So is the terrain.");
                App.X("key Return");
                App.Wait(() => Dialog() == null, 5, "the message stays");

                var file = MBTiles.Open(Directory.GetFiles(drives + "/FETCH/Maps", "*.mbtiles", SearchOption.AllDirectories).Single());
                Assert.AreEqual((7, 10), (file.MinZoom, file.MaxZoom), said);
                CollectionAssert.AreEqual(tile, file.Read(8, 133, 89));
                File.Delete(srtm.datadirectory + "/N47E008.hgt");
                Assert.AreEqual(drives + "/FETCH/Maps/Terrain/N47E008.hgt", srtm.Find("N47E008.hgt"), said);
                App.Wait(() => App.Ask(() => OfflineMaps.Instance.Sources.Length) == 1, 10, "it is no source");
            }
            finally
            {
                GMaps.Instance.Mode = AccessMode.CacheOnly;
                server.Stop();
                Directory.Delete(drives + "/FETCH", true);
            }
        }
    }
}
