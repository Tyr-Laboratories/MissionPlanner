using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using GMap.NET;
using GMap.NET.CacheProviders;
using GMap.NET.Internals;
using GMap.NET.MapProviders;
using GMap.NET.Projections;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;

namespace MissionPlannerTests.Maps
{
    /// <summary>
    /// Offline maps, over folders that stand in for the drives. The files are SQLite's, which Mission
    /// Planner has under Mono alone, so on Windows these tests are inconclusive.
    /// </summary>
    [TestClass]
    public class OfflineMapsTests
    {
        string root;

        [TestInitialize]
        public void Start()
        {
            if (!MBTiles.Available)
                Assert.Inconclusive("no SQLite here");
            root = Path.Combine(Path.GetTempPath(), "maps-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "own"));
            Directory.CreateDirectory(Path.Combine(root, "media"));
            Settings.Instance["OfflineMapDrives"] = Path.Combine(root, "media");
            Settings.Instance["OfflineMapsHidden"] = null;
            CustomMapServer.Url = "";
            srtm.datadirectory = Path.Combine(root, "own", "srtm");
            Directory.CreateDirectory(srtm.datadirectory);
            GMaps.Instance.PrimaryCache = new Store();
            GMaps.Instance.Mode = AccessMode.ServerAndCache;
            GMaps.Instance.MemoryCache.Clear();
            GMapProvider.TileImageProxy = new Pictures();
            MapDrives.LookAgain();
            OfflineMaps.Instance.Refresh();
        }

        [TestCleanup]
        public void Stop()
        {
            if (root != null)
                Directory.Delete(root, true);
        }

        // A file as another program makes it, by the standard: the rows are counted from the south.
        string File(string drive, string source, string area, string type, string credit, params Tuple<int, int, int, string>[] pictures)
        {
            var folder = Path.Combine(root, "media", drive, "Maps", source);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, area + ".mbtiles");
            using (var db = MBTiles.Connect(path, true))
            {
                Do(db, "create table map.metadata (name text, value text)");
                Do(db, "create table map.tiles (zoom_level integer, tile_column integer, tile_row integer, tile_data blob)");
                Do(db, "create unique index map.tile_index on tiles (zoom_level, tile_column, tile_row)");
                foreach (var pair in new[] {"name/" + area, "format/jpg", "type/" + type, "attribution/" + credit})
                    Do(db, "insert into metadata values ('" + pair.Split('/')[0] + "', '" + pair.Substring(pair.IndexOf('/') + 1).Replace("'", "''") + "')");
                foreach (var p in pictures)
                    Do(db, string.Format("insert into tiles values ({0}, {1}, {2}, x'{3}')", p.Item1, p.Item2,
                        (1 << p.Item1) - 1 - p.Item3, string.Concat(Encoding.ASCII.GetBytes(p.Item4).Select(b => b.ToString("x2")))));
            }
            MapDrives.LookAgain();
            return path;
        }

        static void Covers(string path, string bounds)
        {
            using (var db = MBTiles.Connect(path, true))
                Do(db, "insert into metadata values ('bounds', '" + bounds + "')");
        }

        static void Do(IDbConnection db, string sql)
        {
            using (var command = db.CreateCommand())
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }

        static Tuple<int, int, int, string> P(int zoom, int x, int y, string text)
        {
            return Tuple.Create(zoom, x, y, text);
        }

        static string Text(byte[] picture)
        {
            return picture == null ? null : Encoding.ASCII.GetString(picture);
        }

        static string Ask(GMapProvider map, int zoom, int x, int y)
        {
            Exception ex;
            var image = GMaps.Instance.GetImageFrom(map, new GPoint(x, y), zoom, out ex);
            return image == null ? null : Text(image.Data.ToArray());
        }

        static string[] Names(IEnumerable<GMapProvider> maps)
        {
            return maps.Select(m => m.Name).ToArray();
        }

        // The map library.

        [TestMethod]
        public void A_map_on_a_disk_shows_in_every_access_mode_and_is_stored_nowhere()
        {
            File("A", "Photos", "Here", "baselayer", "", P(14, 3086, 6438, "here"));
            OfflineMaps.Instance.Refresh();
            var photos = OfflineMaps.Instance.Sources.Single();
            foreach (AccessMode mode in Enum.GetValues(typeof(AccessMode)))
            {
                GMaps.Instance.Mode = mode;
                GMaps.Instance.MemoryCache.Clear();
                Assert.AreEqual("here", Ask(photos, 14, 3086, 6438), mode.ToString());
            }
            Assert.AreEqual(0, ((Store) GMaps.Instance.PrimaryCache).Asked);
        }

        [TestMethod]
        public void A_map_from_the_internet_keeps_to_the_access_mode()
        {
            var online = Online.Named("online");
            GMaps.Instance.Mode = AccessMode.CacheOnly;
            Assert.IsNull(Ask(online, 3, 1, 1));
            GMaps.Instance.Mode = AccessMode.ServerAndCache;
            Assert.AreEqual("online 3/1/1", Ask(online, 3, 1, 1));
        }

        // What the map draws at a place, from the bottom up, as its own core loads it.
        static string View(PointLatLng place, int zoom)
        {
            GMaps.Instance.MemoryCache.Clear();
            var map = MercatorProjection.Instance;
            var at = map.FromPixelToTileXY(map.FromLatLngToPixel(place, zoom));
            var core = new Core {Provider = OfflineMaps.Instance, minZoom = 0, maxZoom = 24, fillEmptyTiles = true, Zoom = zoom};
            core.OnMapSizeChanged(300, 300);
            core.OnMapOpen();
            core.Position = place;
            core.ReloadMap();
            for (int i = 0; i < 20 && !core.Matrix.GetTileWithNoLock(zoom, at).NotEmpty; i++)
                System.Threading.Thread.Sleep(100);
            var tile = core.Matrix.GetTileWithNoLock(zoom, at);
            var seen = tile.NotEmpty ? string.Join(", ", tile.Overlays.Select(p => Text(p.Data.ToArray()) + (p.IsParent ? " x" + p.Ix : ""))) : "";
            core.OnMapClose();
            return seen;
        }

        static readonly PointLatLng Canyon = new PointLatLng(36.1, -112.1);
        static readonly PointLatLng City = new PointLatLng(33.45, -112.07);

        // The picture at a place, and those around it, which the map asks for too.
        static Tuple<int, int, int, string>[] Around(PointLatLng place, int zoom, string text)
        {
            var map = MercatorProjection.Instance;
            var at = map.FromPixelToTileXY(map.FromLatLngToPixel(place, zoom));
            return new[] {P(zoom, (int) at.X, (int) at.Y, text)};
        }

        [TestMethod]
        public void Every_zoom_shows_its_own_picture_and_past_the_deepest_that_one_is_enlarged()
        {
            File("A", "Photos", "Here", "baselayer", "", Enumerable.Range(16, 5).SelectMany(z => Around(Canyon, z, "at " + z)).ToArray());
            OfflineMaps.Instance.Refresh();
            foreach (var zoom in new[] {17, 18, 20})
                Assert.AreEqual("at " + zoom, View(Canyon, zoom));
            Assert.AreEqual("at 20 x4", View(Canyon, 22));
        }

        [TestMethod]
        public void An_enlarged_full_map_hides_no_sharper_one()
        {
            File("A", "Above", "City", "baselayer", "", Around(Canyon, 6, "wide").Concat(Around(City, 14, "city")).ToArray());
            File("A", "Below", "Canyon", "baselayer", "", Around(Canyon, 5, "wider").Concat(Around(Canyon, 12, "canyon")).ToArray());
            OfflineMaps.Instance.Refresh();
            Assert.AreEqual("canyon", View(Canyon, 12));
            Assert.AreEqual("canyon x4", View(Canyon, 14));
            Assert.AreEqual("wider x32, wide x16", View(Canyon, 10));
            // One under a sharper one is covered by it.
            Assert.AreEqual("wider x512, city", View(City, 14));
        }

        [TestMethod]
        public void Any_number_of_sources_can_be_shown_at_one_place()
        {
            var names = Enumerable.Range(1, 9).Select(i => "Layer " + i).ToArray();
            foreach (var name in names)
                File("A", name, "Here", "overlay", "", Around(Canyon, 12, name));
            OfflineMaps.Instance.Refresh();
            Assert.AreEqual(string.Join(", ", names.Reverse()), View(Canyon, 12));
        }

        [TestMethod]
        public void A_layer_is_enlarged_over_full_maps_in_its_own_area_alone()
        {
            File("A", "Photos", "Both", "baselayer", "", Around(Canyon, 15, "canyon").Concat(Around(City, 15, "city")).ToArray());
            Covers(File("A", "Rivers", "City", "overlay", "", Around(Canyon, 6, "wide").Concat(Around(City, 14, "river")).ToArray()), "-112.2,33.3,-111.9,33.6");
            OfflineMaps.Instance.Refresh();
            Assert.AreEqual("canyon", View(Canyon, 15));
            Assert.AreEqual("city, river x2", View(City, 15));
            Assert.AreEqual("wide", View(Canyon, 6));
        }

        // The files.

        [TestMethod]
        public void Any_name_will_do_for_a_drive_a_folder_and_a_file()
        {
            foreach (var name in new[] {"Phoenix, AZ", "a;b=c", "it's \"so\"", "100% #1 & more", "\u00dcber \u65e5", "file:x", "|DataDirectory|"})
            {
                Assert.AreEqual("a", Text(MBTiles.Open(File(name, name, name, "baselayer", "", P(3, 1, 2, "a"))).Read(3, 1, 2)), name);
                Directory.Delete(Path.Combine(root, "media", name), true);
            }

            Directory.CreateDirectory(Path.Combine(root, "media", "Phoenix, AZ"));
            Assert.AreEqual("1 of 1 pictures are on the USB drive.", Fetch(Online.Named("Photos of Earth"), At(5, 6)));
        }

        [TestMethod]
        public void A_file_gives_the_picture_at_its_place_and_says_what_it_is()
        {
            var path = File("A", "Rivers", "Here; = 'there'", "overlay", "<a href=\"x\">U.S. Geological Survey</a> &amp; co",
                P(3, 1, 2, "north"), P(3, 1, 5, "south"), P(12, 9, 9, "deep"));
            var file = MBTiles.Open(path);
            Assert.AreEqual("north", Text(file.Read(3, 1, 2)));
            Assert.AreEqual("south", Text(file.Read(3, 1, 5)));
            Assert.IsNull(file.Read(3, 2, 2));
            Assert.IsTrue(file.Layer);
            Assert.AreEqual("U.S. Geological Survey & co", file.Credit);
            Assert.AreEqual(3, file.MinZoom);
            Assert.AreEqual(12, file.MaxZoom);
        }

        [TestMethod]
        public void No_file_stays_open()
        {
            var file = MBTiles.Open(File("A", "Photos", "Here", "baselayer", "", P(3, 1, 2, "a")));
            file.Read(3, 1, 2);
            foreach (var fd in Directory.GetFileSystemEntries("/proc/self/fd"))
                Assert.IsFalse(Mono_ReadLink(fd).Contains(".mbtiles"), fd);
        }

        static string Mono_ReadLink(string path)
        {
            var info = new System.Diagnostics.ProcessStartInfo("readlink", path.Replace("self", System.Diagnostics.Process.GetCurrentProcess().Id.ToString()))
                {UseShellExecute = false, RedirectStandardOutput = true};
            using (var process = System.Diagnostics.Process.Start(info))
                return process.StandardOutput.ReadToEnd();
        }

        [TestMethod]
        public void A_file_that_cannot_be_read_is_none()
        {
            var path = File("A", "Photos", "Here", "baselayer", "", P(3, 1, 2, "a"));
            System.IO.File.WriteAllText(path + "2", "not a map");
            System.IO.File.WriteAllText(path + "3", "");
            Assert.IsNull(MBTiles.Open(path + "2"));
            Assert.IsNull(MBTiles.Open(path + "3"));
            Assert.IsNull(MBTiles.Open(path + "4"));
            Assert.IsFalse(System.IO.File.Exists(path + "4"));
        }

        [TestMethod]
        public void A_written_file_has_its_name_only_when_it_is_whole()
        {
            Directory.CreateDirectory(Path.Combine(root, "w"));
            var path = Path.Combine(root, "w", "new.mbtiles");
            using (var writer = new MBTilesWriter(path, "new", "some map", Everywhere, true, "Someone"))
            {
                writer.Add(5, 3, 4, Encoding.ASCII.GetBytes("one"));
                writer.Add(5, 3, 4, Encoding.ASCII.GetBytes("again"));
                writer.Add(6, 7, 8, Encoding.ASCII.GetBytes("two"));
                Assert.IsTrue(writer.Has(5, 3, 4));
                Assert.IsFalse(writer.Has(5, 4, 3));
                Assert.IsFalse(System.IO.File.Exists(path));
                writer.Finish();
            }
            var file = MBTiles.Open(path);
            Assert.AreEqual("one", Text(file.Read(5, 3, 4)));
            Assert.AreEqual("two", Text(file.Read(6, 7, 8)));
            Assert.AreEqual("some map", file.Source);
            Assert.AreEqual("Someone", file.Credit);
            Assert.IsTrue(file.Layer);
            Assert.AreEqual(1, Directory.GetFiles(Path.Combine(root, "w")).Length);

            using (var writer = new MBTilesWriter(Path.Combine(root, "w", "cut.mbtiles"), "cut", "some map", Everywhere, false, ""))
                writer.Add(5, 3, 4, Encoding.ASCII.GetBytes("one"));
            Assert.AreEqual(1, Directory.GetFiles(Path.Combine(root, "w")).Length);
        }

        // The drives and the sources.

        void Three()
        {
            File("A", "USGS Topo", "Here", "baselayer", "USGS", P(3, 1, 2, "topo"));
            File("A", "USGS Imagery", "Here", "baselayer", "USGS", P(3, 1, 2, "photo"));
            File("A", "USGS Rivers", "Here", "overlay", "Rivers of USGS", P(3, 1, 2, "river"));
            Directory.CreateDirectory(Path.Combine(root, "media", "A", "Maps", "Empty"));
            Directory.CreateDirectory(Path.Combine(root, "media", "A", "Maps", "Terrain"));
            System.IO.File.WriteAllText(Path.Combine(root, "media", "A", "Maps", "USGS Topo", "._Here.mbtiles"), "a Mac's own");
        }

        [TestMethod]
        public void Each_folder_with_a_map_is_a_source_and_layers_are_on_top()
        {
            Three();
            Assert.IsTrue(OfflineMaps.Instance.Refresh());
            Assert.IsFalse(OfflineMaps.Instance.Refresh());
            CollectionAssert.AreEqual(new[] {"USGS Rivers", "USGS Imagery", "USGS Topo"}, Names(OfflineMaps.Instance.Sources));
            CollectionAssert.AreEqual(new[] {"USGS Topo", "USGS Imagery", "USGS Rivers"}, Names(OfflineMaps.Instance.Overlays));
            Assert.AreEqual("Rivers of USGS; USGS", OfflineMaps.Instance.Copyright);
        }

        [TestMethod]
        public void A_source_that_is_not_ticked_stays_so()
        {
            Three();
            OfflineMaps.Instance.Refresh();
            var changes = 0;
            Action count = () => changes++;
            OfflineMaps.Instance.Changed += count;
            OfflineMaps.Instance.Show("USGS Imagery", false);
            OfflineMaps.Instance.Show("USGS Rivers", false);
            OfflineMaps.Instance.Show("USGS Rivers", true);
            OfflineMaps.Instance.Changed -= count;
            Assert.AreEqual(3, changes);
            Assert.AreEqual("USGS Imagery", Settings.Instance["OfflineMapsHidden"]);
            Assert.IsTrue(OfflineMaps.Instance.Hidden("USGS Imagery"));
            CollectionAssert.AreEqual(new[] {"USGS Topo", "USGS Rivers"}, Names(OfflineMaps.Instance.Overlays));

            Directory.Move(Path.Combine(root, "media", "A"), Path.Combine(root, "A"));
            MapDrives.LookAgain();
            Assert.IsTrue(OfflineMaps.Instance.Refresh());
            Assert.AreEqual(0, OfflineMaps.Instance.Sources.Length);
            Assert.AreEqual(0, OfflineMaps.Instance.Overlays.Length);
            Assert.IsFalse(MapDrives.AnyDrive);

            Directory.Move(Path.Combine(root, "A"), Path.Combine(root, "media", "A"));
            File("A", "New", "Here", "baselayer", "", P(3, 1, 2, "new"));
            Assert.IsTrue(OfflineMaps.Instance.Refresh());
            CollectionAssert.AreEqual(new[] {"USGS Topo", "New", "USGS Rivers"}, Names(OfflineMaps.Instance.Overlays));
        }

        [TestMethod]
        public void A_drive_with_no_maps_is_a_change_too()
        {
            Assert.IsFalse(OfflineMaps.Instance.Refresh());
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            Assert.IsTrue(OfflineMaps.Instance.Refresh());
            Assert.IsFalse(OfflineMaps.Instance.Refresh());
            Directory.Delete(Path.Combine(root, "media", "A"));
            Assert.IsTrue(OfflineMaps.Instance.Refresh());
        }

        [TestMethod]
        public void One_source_can_be_many_files_on_many_drives_and_one_of_them_damaged()
        {
            File("A", "Photos", "Here", "baselayer", "USGS", P(3, 1, 2, "here"));
            File("B", "Photos", "There", "baselayer", "USGS", P(4, 1, 2, "there"));
            System.IO.File.WriteAllText(Path.Combine(root, "media", "A", "Maps", "Photos", "Broken.mbtiles"), "x");
            OfflineMaps.Instance.Refresh();
            var photos = OfflineMaps.Instance.Sources.Single();
            Assert.AreEqual("here", Ask(photos, 3, 1, 2));
            Assert.AreEqual("there", Ask(photos, 4, 1, 2));
            Assert.AreEqual(4, photos.SharpestAt(At(1, 2), 4));
        }

        [TestMethod]
        public void A_picture_asked_for_after_the_drive_has_gone_is_none()
        {
            File("A", "Photos", "Here", "baselayer", "", P(3, 1, 2, "here"));
            OfflineMaps.Instance.Refresh();
            var photos = OfflineMaps.Instance.Sources.Single();
            Directory.Delete(Path.Combine(root, "media", "A"), true);
            Assert.IsNull(Ask(photos, 3, 1, 2));
        }

        // Terrain.

        void Square(string folder, string name, short height)
        {
            Directory.CreateDirectory(folder);
            var bytes = new byte[1201 * 1201 * 2];
            for (int i = 0; i < bytes.Length; i += 2)
            {
                bytes[i] = (byte) (height >> 8);
                bytes[i + 1] = (byte) height;
            }
            System.IO.File.WriteAllBytes(Path.Combine(folder, name), bytes);
        }

        [TestMethod]
        public void Terrain_on_a_drive_is_used_while_another_square_waits_for_its_download()
        {
            srtm.baseurl1sec = srtm.baseurl = "http://127.0.0.1:9/";
            Assert.AreEqual(srtm.tiletype.invalid, srtm.getAltitude(-41.5, 11.5).currenttype);
            Assert.AreEqual(srtm.tiletype.invalid, srtm.getAltitude(-42.5, 11.5).currenttype);
            var terrain = Path.Combine(root, "media", "A", "Maps", "Terrain");
            Square(terrain, "S43E011.hgt", 321);
            Square(terrain, "S44E011.hgt", 0);
            MapDrives.LookAgain();
            Assert.AreEqual(srtm.tiletype.invalid, srtm.getAltitude(-41.5, 11.5).currenttype);
            var there = srtm.getAltitude(-42.5, 11.5);
            Assert.AreEqual(srtm.tiletype.valid, there.currenttype);
            Assert.AreEqual(321, there.alt, 0.01);
            var sea = srtm.getAltitude(-43.5, 11.5);
            Assert.AreEqual(srtm.tiletype.valid, sea.currenttype);
            Assert.AreEqual(0, sea.alt, 0.01);
        }

        [TestMethod]
        public void A_broken_square_hides_no_good_one()
        {
            srtm.baseurl1sec = srtm.baseurl = "http://127.0.0.1:9/";
            foreach (var broken in new[] {srtm.datadirectory, Path.Combine(root, "media", "A", "Maps", "Terrain")})
            {
                Directory.CreateDirectory(broken);
                System.IO.File.WriteAllText(Path.Combine(broken, "S46E011.hgt"), "half of it");
            }

            Square(Path.Combine(root, "media", "B", "Maps", "Terrain"), "S46E011.hgt", 123);
            MapDrives.LookAgain();
            Assert.AreEqual(123, srtm.getAltitude(-45.5, 11.5).alt, 0.01);
        }

        // Prefetch.

        static readonly RectLatLng Everywhere = RectLatLng.FromLTRB(-180, 85, 180, -85);
        static readonly DateTime Noon = new DateTime(2026, 12, 30, 12, 5, 0);

        static string Fetch(GMapProvider map, params GPoint[] places)
        {
            using (var fetch = Begin(map))
            {
                foreach (var place in places)
                    fetch.Save(14, place);
                return End(fetch);
            }
        }

        static MapPrefetch Begin(GMapProvider map, params RectLatLng[] areas)
        {
            return MapPrefetch.Start(map, areas.Length > 0 ? areas : new[] {Everywhere}, Noon);
        }

        static string End(MapPrefetch fetch, bool terrain = false, bool stopped = false)
        {
            fetch.Finish();
            if (terrain)
                fetch.Terrain(() => false);
            return fetch.Message(stopped);
        }

        static GPoint At(int x, int y)
        {
            return new GPoint(x, y);
        }

        string OnDrive(string rest)
        {
            return Path.Combine(root, "media", "A", "Maps", rest);
        }

        [TestMethod]
        public void Prefetch_makes_a_folder_for_the_map_which_is_then_a_source()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            map.Copyright = "Someone & co";
            Assert.AreEqual("2 of 2 pictures are on the USB drive.", Fetch(map, At(5, 6), At(5, 7)));
            var file = MBTiles.Open(OnDrive("Photos of Earth/Prefetch 2026-12-30 12-05.mbtiles"));
            Assert.AreEqual("Photos of Earth 14/5/6", Text(file.Read(14, 5, 6)));
            Assert.AreEqual("Someone & co", file.Credit);
            Assert.IsFalse(file.Layer);
            OfflineMaps.Instance.Refresh();
            CollectionAssert.AreEqual(new[] {"Photos of Earth"}, Names(OfflineMaps.Instance.Overlays));
            Assert.AreEqual("Photos of Earth 14/5/7", Ask(OfflineMaps.Instance.Sources[0], 14, 5, 7));
            // Mission Planner's own store was asked for each, and was given none.
            Assert.AreEqual(0, ((Store) GMaps.Instance.PrimaryCache).Stored);
        }

        [TestMethod]
        public void Prefetch_leaves_out_what_the_drive_has_also_in_a_renamed_folder()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            Fetch(map, At(5, 6), At(5, 7));
            Directory.Move(OnDrive("Photos of Earth"), OnDrive("Our valley"));
            map.Asked = 0;
            Assert.AreEqual("3 of 3 pictures are on the USB drive.", Fetch(map, At(5, 6), At(5, 7), At(5, 8), At(5, 8)));
            Assert.AreEqual(1, map.Asked);
            Assert.AreEqual(1, Directory.GetDirectories(OnDrive("")).Length);
            Assert.AreEqual(2, Directory.GetFiles(OnDrive("Our valley")).Length);
            Assert.AreEqual("3 of 3 pictures are on the USB drive.", Fetch(map, At(5, 6), At(5, 7), At(5, 8)));
            Assert.AreEqual(2, Directory.GetFiles(OnDrive("Our valley")).Length);
        }

        [TestMethod]
        public void Prefetch_of_a_map_made_of_layers_makes_a_source_of_each()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var labels = Online.Named("Labels");
            labels.Under = Online.Named("Photos of Earth");
            Fetch(labels.Under, At(5, 6));
            Assert.AreEqual("1 of 1 pictures are on the USB drive.", Fetch(labels, At(5, 6)));
            Assert.AreEqual(1, labels.Asked);
            OfflineMaps.Instance.Refresh();
            CollectionAssert.AreEqual(new[] {"Photos of Earth", "Labels"}, Names(OfflineMaps.Instance.Overlays));
            Assert.IsTrue(OfflineMaps.Instance.Sources[0].Layer);
        }

        [TestMethod]
        public void Prefetch_says_what_it_could_not_get()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            using (var fetch = Begin(map))
            {
                Assert.IsTrue(fetch.Save(14, At(5, 6)));
                map.Down = true;
                Assert.IsFalse(fetch.Save(14, At(5, 7)));
                Assert.AreEqual("1 of 2 pictures are on the USB drive. Prefetch the same area again for the rest.", End(fetch));
            }
        }

        [TestMethod]
        public void A_picture_that_comes_after_the_end_is_left_out()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            using (var fetch = Begin(map))
            {
                fetch.Save(14, At(5, 6));
                var late = true;
                map.Gate = new System.Threading.ManualResetEvent(false);
                var worker = new System.Threading.Thread(() => late = fetch.Save(14, At(5, 7)));
                worker.Start();
                while (map.Asked < 2)
                    System.Threading.Thread.Sleep(1);
                Assert.AreEqual("1 pictures are on the USB drive. The rest is missing, since you stopped it.", End(fetch, false, true));
                map.Gate.Set();
                worker.Join();
                Assert.IsFalse(late);
                CollectionAssert.AreEqual(new[] {"Prefetch 2026-12-30 12-05.mbtiles"},
                    Directory.GetFiles(OnDrive("Photos of Earth")).Select(Path.GetFileName).ToArray());
            }
        }

        [TestMethod]
        public void A_prefetch_that_was_cut_short_shows_all_that_it_saved()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            var projection = MercatorProjection.Instance;
            var from = projection.FromPixelToLatLng(100 * 256 + 9, 200 * 256 + 9, 10);
            var to = projection.FromPixelToLatLng(101 * 256 - 9, 201 * 256 - 9, 10);
            var area = RectLatLng.FromLTRB(from.Lng, from.Lat, to.Lng, to.Lat);
            var places = projection.GetAreaTileList(area, 13, 0);
            using (var fetch = Begin(map, area))
            {
                foreach (var place in places)
                    fetch.Save(13, place);
                fetch.Save(14, At(1600, 3200));
                End(fetch, false, true);
            }

            OfflineMaps.Instance.Refresh();
            var source = OfflineMaps.Instance.Sources.Single();
            Assert.AreEqual(64, places.Count(place => Ask(source, 13, (int) place.X, (int) place.Y) != null));
            Assert.AreEqual(14, source.SharpestAt(At(1615, 3215), 14));
            Assert.AreEqual(0, source.SharpestAt(At(1700, 3215), 14));
            map.Asked = 0;
            using (var fetch = Begin(map, area))
                foreach (var place in places)
                    fetch.Save(13, place);
            Assert.AreEqual(0, map.Asked);
        }

        [TestMethod]
        public void Prefetch_downloads_nothing_when_only_the_store_is_allowed()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            GMaps.Instance.Mode = AccessMode.CacheOnly;
            Fetch(map, At(5, 6));
            Assert.AreEqual(0, map.Asked);
        }

        [TestMethod]
        public void A_drive_that_cannot_be_written_to_is_not_said_to_have_gone()
        {
            Directory.CreateDirectory(OnDrive(""));
            System.IO.File.WriteAllText(OnDrive("Photos of Earth"), "a file in the folder's place");
            var said = Fetch(Online.Named("Photos of Earth"), At(5, 6));
            StringAssert.StartsWith(said, "The USB drive cannot be written to: ");
            StringAssert.EndsWith(said, ". What this prefetch had saved is lost.");
        }

        [TestMethod]
        public void Prefetch_with_nothing_had_leaves_no_file()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            map.Down = true;
            Assert.AreEqual("0 of 1 pictures are on the USB drive. Prefetch the same area again for the rest.", Fetch(map, At(5, 6)));
            Assert.IsFalse(Directory.Exists(OnDrive("Photos of Earth")));
        }

        [TestMethod]
        public void A_drive_that_goes_costs_that_prefetch_alone()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            var map = Online.Named("Photos of Earth");
            Fetch(map, At(5, 6));
            var before = System.IO.File.ReadAllBytes(OnDrive("Photos of Earth/Prefetch 2026-12-30 12-05.mbtiles"));
            using (var fetch = Begin(map))
            {
                fetch.Save(14, At(5, 7));
                Directory.Move(Path.Combine(root, "media", "A"), Path.Combine(root, "A"));
                map.Asked = 0;
                fetch.Save(14, At(5, 8));
                Assert.AreEqual("The USB drive has gone. What this prefetch had saved is lost.", End(fetch));
            }

            Directory.Move(Path.Combine(root, "A"), Path.Combine(root, "media", "A"));
            CollectionAssert.AreEqual(before, System.IO.File.ReadAllBytes(OnDrive("Photos of Earth/Prefetch 2026-12-30 12-05.mbtiles")));
            Assert.AreEqual("2 of 2 pictures are on the USB drive.", Fetch(map, At(5, 6), At(5, 7)));
            Assert.AreEqual(0, Directory.GetFiles(OnDrive("Photos of Earth"), "*.part").Length);
            Assert.AreEqual(2, Directory.GetFiles(OnDrive("Photos of Earth")).Length);
        }

        [TestMethod]
        public void A_full_drive_ends_it_and_what_there_is_can_be_read()
        {
            var small = "/dev/shm/maps-" + Guid.NewGuid().ToString("N");
            Settings.Instance["OfflineMapDrives"] = small;
            Directory.CreateDirectory(Path.Combine(small, "A"));
            try
            {
                var room = MapPrefetch.Room("/dev/shm") - MapPrefetch.Spare - 3000000;
                Assert.IsTrue(room > 0 && room < 100000000, "/dev/shm has no small room: " + room);
                System.IO.File.WriteAllBytes(Path.Combine(small, "filler"), new byte[room]);
                var map = Online.Named("Photos of Earth");
                map.Size = 100000;
                using (var fetch = Begin(map))
                {
                    var got = 0;
                    for (int i = 0; i < 100; i++)
                        got += fetch.Save(14, At(5, i)) ? 1 : 0;
                    Assert.IsTrue(fetch.Stopped);
                    Assert.IsTrue(got > 5 && got < 50, "got " + got);
                    Assert.AreEqual(got + " pictures are on the USB drive. The drive is full, so the rest is missing.", End(fetch));
                    Assert.IsTrue(map.Asked < 60);
                }

                // A drive that is full from the start gets no file at all.
                Assert.AreEqual("0 pictures are on the USB drive. The drive is full, so the rest is missing.", Fetch(Online.Named("Other"), At(5, 6)));
                Assert.IsFalse(Directory.Exists(Path.Combine(small, "A", "Maps", "Other")));

                OfflineMaps.Instance.Refresh();
                Assert.IsNotNull(Ask(OfflineMaps.Instance.Sources.Single(), 14, 5, 3));
            }
            finally
            {
                Directory.Delete(small, true);
                Online.Named("Photos of Earth").Size = 0;
            }
        }

        [TestMethod]
        public void Terrain_that_does_not_fit_costs_no_picture()
        {
            var small = "/dev/shm/maps-" + Guid.NewGuid().ToString("N");
            Settings.Instance["OfflineMapDrives"] = small;
            Directory.CreateDirectory(Path.Combine(small, "A"));
            try
            {
                // Room for one square and a half.
                var room = MapPrefetch.Room("/dev/shm") - MapPrefetch.Spare - 4500000;
                Assert.IsTrue(room > 0 && room < 100000000, "/dev/shm has no small room: " + room);
                System.IO.File.WriteAllBytes(Path.Combine(small, "filler"), new byte[room]);
                foreach (var name in new[] {"S42E021.hgt", "S42E022.hgt", "S42E023.hgt", "S42E024.hgt"})
                    Square(srtm.datadirectory, name, 7);
                using (var fetch = Begin(Online.Named("Photos of Earth"), RectLatLng.FromLTRB(21.5, -41.5, 24.5, -41.6)))
                {
                    fetch.Save(14, At(5, 6));
                    Assert.AreEqual("1 of 1 pictures are on the USB drive. The drive is full, so some of the terrain is missing.", End(fetch, true));
                }

                Assert.AreEqual(2, Directory.GetFiles(Path.Combine(small, "A", "Maps", "Terrain")).Length);
                OfflineMaps.Instance.Refresh();
                Assert.IsNotNull(Ask(OfflineMaps.Instance.Sources.Single(), 14, 5, 6));
            }
            finally
            {
                Directory.Delete(small, true);
            }
        }

        [TestMethod]
        public void Prefetch_is_not_for_a_map_of_another_projection_nor_without_a_drive()
        {
            var map = Online.Named("Photos of Earth");
            Assert.IsTrue(MapPrefetch.Possible(map));
            Assert.IsNull(Begin(map));
            var other = Online.Named("Other");
            other.Kind = GMapProviders.YandexMap.Projection;
            Assert.IsFalse(MapPrefetch.Possible(other));
            Settings.Instance["OfflineMapDrives"] = null;
            Assert.IsFalse(MapPrefetch.Possible(map));
        }

        [TestMethod]
        public void Prefetch_saves_the_terrain_of_its_area()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            using (var server = new Server())
            {
                srtm.baseurl1sec = server.Url + "SRTM1/";
                srtm.baseurl = server.Url + "SRTM3/";
                Square(srtm.datadirectory, "S42E021.hgt", 7);
                var map = Online.Named("Photos of Earth");
                Directory.CreateDirectory(OnDrive("Terrain"));
                System.IO.File.WriteAllText(OnDrive("Terrain/S42E021.hgt"), "half of it");
                System.IO.File.WriteAllText(OnDrive("Terrain/S42E099.hgt.part"), "cut off");
                // Three squares: one Mission Planner has, one the server has, and one of sea.
                using (var fetch = Begin(map, RectLatLng.FromLTRB(21.5, -41.5, 23.5, -41.6)))
                {
                    fetch.Save(14, At(5, 6));
                    Assert.AreEqual("1 of 1 pictures are on the USB drive. So is the terrain.", End(fetch, true));
                }
            }

            CollectionAssert.AreEqual(new[] {"S42E021.hgt", "S42E022.hgt", "S42E023.hgt"},
                Directory.GetFiles(OnDrive("Terrain")).Select(Path.GetFileName).OrderBy(name => name).ToArray());
            // The ground station's disk keeps what it had, and gets no more.
            CollectionAssert.AreEqual(new[] {"S42E021.hgt"},
                Directory.GetFiles(srtm.datadirectory, "*.hgt*").Select(Path.GetFileName).ToArray());
            srtm.datadirectory = Path.Combine(root, "own", "other");
            MapDrives.LookAgain();
            Assert.AreEqual(7, srtm.getAltitude(-41.5, 21.5).alt, 0.01);
            Assert.AreEqual(9, srtm.getAltitude(-41.5, 22.5).alt, 0.01);
            Assert.IsTrue(System.IO.File.ReadAllBytes(OnDrive("Terrain/S42E023.hgt")).All(b => b == 0));
        }

        [TestMethod]
        public void Prefetch_says_when_there_is_no_terrain()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            srtm.baseurl1sec = srtm.baseurl = "http://127.0.0.1:9/";
            using (var fetch = Begin(Online.Named("Photos of Earth"), RectLatLng.FromLTRB(31.5, -41.5, 31.6, -41.6)))
            {
                fetch.Save(14, At(5, 6));
                Assert.AreEqual("1 of 1 pictures are on the USB drive. The terrain could not be saved.", End(fetch, true));
            }

            using (var fetch = Begin(Online.Named("Photos of Earth"), RectLatLng.FromLTRB(-125, 49, -66, 25)))
            {
                fetch.Save(14, At(5, 6));
                Assert.AreEqual("1 of 1 pictures are on the USB drive. The area is too large for its terrain.", End(fetch, true));
            }

            using (var fetch = Begin(Online.Named("Photos of Earth"), RectLatLng.FromLTRB(31.5, -41.5, 31.6, -41.6)))
            {
                fetch.Save(14, At(5, 6));
                fetch.Finish();
                fetch.Terrain(() => true);
                Assert.AreEqual("1 of 1 pictures are on the USB drive. Some of the terrain is missing, since you stopped it.", fetch.Message(false));
            }

            Assert.IsFalse(Directory.Exists(OnDrive("Terrain")));
        }

        // The map server.

        [TestMethod]
        public void The_map_server_is_asked_by_its_address()
        {
            using (var server = new Server())
            {
                CustomMapServer.Url = server.Url + "a/{z}/{x}/{y}.png?key=1";
                Assert.IsNotNull(CustomMapServer.Instance.GetTileImage(At(3, 4), 5));
                CustomMapServer.Url = server.Url + "b/{z}/{y}/{x}";
                Assert.IsNotNull(CustomMapServer.Instance.GetTileImage(At(3, 4), 5));
                CollectionAssert.AreEqual(new[] {"/a/5/3/4.png?key=1", "/b/5/4/3"}, server.Asked);
            }
        }

        [TestMethod]
        public void The_map_servers_address_needs_all_three_numbers()
        {
            Assert.IsNull(CustomMapServer.Missing(""));
            Assert.IsNull(CustomMapServer.Missing("https://a.b/{z}/{y}/{x}.jpg"));
            Assert.AreEqual("The address needs {x} and {y}", CustomMapServer.Missing("https://a.b/{z}/"));
            Assert.AreEqual("The address needs {z}, {x} and {y}", CustomMapServer.Missing("https://a.b/"));
            Assert.AreEqual("The address needs to start with http:// or https://", CustomMapServer.Missing("a.b/{z}/{y}/{x}.jpg"));
            Exception none = null;
            try
            {
                CustomMapServer.Instance.GetTileImage(At(3, 4), 5);
            }
            catch (Exception ex)
            {
                none = ex;
            }

            Assert.AreEqual("No map server is set. Add one in Config > Planner", none.Message);
        }

        [TestMethod]
        public void A_new_address_forgets_the_old_servers_pictures()
        {
            var store = new MyImageCache {CacheLocation = Path.Combine(root, "own", "gmapcache") + "/"};
            CustomMapServer.Use("http://one/{z}/{x}/{y}");
            ((PureImageCache) store).PutImageToCache(new byte[] {1}, CustomMapServer.Instance.DbId, At(3, 4), 5);
            CustomMapServer.Use("http://one/{z}/{x}/{y}");
            Assert.IsTrue(store.CheckImageFromCache(CustomMapServer.Instance.DbId, At(3, 4), 5));
            CustomMapServer.Use("http://two/{z}/{x}/{y}");
            Assert.IsFalse(store.CheckImageFromCache(CustomMapServer.Instance.DbId, At(3, 4), 5));
        }

        [TestMethod]
        public void No_picture_of_the_old_server_comes_after_a_new_address()
        {
            var store = new MyImageCache {CacheLocation = Path.Combine(root, "own", "gmapcache") + "/"};
            GMaps.Instance.PrimaryCache = store;
            using (var server = new Server())
            {
                // Some wait for the disk, which takes about three a second, and one is on its way.
                CustomMapServer.Use(server.Url + "one/{z}/{x}/{y}");
                for (int i = 0; i < 9; i++)
                    Assert.IsNotNull(Ask(CustomMapServer.Instance, 14, 5, i));
                server.Meanwhile = () => CustomMapServer.Use(server.Url + "two/{z}/{x}/{y}");
                Assert.IsNull(Ask(CustomMapServer.Instance, 14, 5, 9));
                server.Meanwhile = null;
                System.Threading.Thread.Sleep(1500);
                var stored = Path.Combine(store.CacheLocation, "Custom Map Server");
                Assert.AreEqual(0, Directory.Exists(stored) ? Directory.GetFiles(stored, "*", SearchOption.AllDirectories).Length : 0);
            }
        }

        [TestMethod]
        public void Two_servers_under_one_name_are_two_sources()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            using (var server = new Server())
            {
                foreach (var layer in new[] {"roads", "photos", "roads"})
                {
                    WMSProvider.CustomWMSURL = server.Url + "wms?key=secret";
                    WMSProvider.szWmsLayer = layer;
                    Fetch(WMSProvider.Instance, At(5, 6));
                }

                Assert.AreEqual(2, server.Asked.Count);
            }

            Assert.AreEqual(2, Directory.GetDirectories(OnDrive("")).Length);
        }

        [TestMethod]
        public void Two_map_servers_get_two_folders_and_no_address_is_on_the_drive()
        {
            Directory.CreateDirectory(Path.Combine(root, "media", "A"));
            using (var server = new Server())
            {
                CustomMapServer.Url = server.Url + "one/{z}/{x}/{y}?key=secret";
                Fetch(CustomMapServer.Instance, At(5, 6));
                CustomMapServer.Url = server.Url + "two/{z}/{x}/{y}?key=secret";
                Fetch(CustomMapServer.Instance, At(5, 6));
                CustomMapServer.Url = server.Url + "one/{z}/{x}/{y}?key=secret";
                Fetch(CustomMapServer.Instance, At(5, 6), At(5, 7));
            }

            Assert.AreEqual(2, Directory.GetFiles(OnDrive("Custom Map Server")).Length);
            Assert.AreEqual(1, Directory.GetFiles(OnDrive("Custom Map Server 2")).Length);
            foreach (var path in Directory.GetFiles(OnDrive(""), "*", SearchOption.AllDirectories))
                Assert.IsFalse(Encoding.ASCII.GetString(System.IO.File.ReadAllBytes(path)).Contains("secret"));
        }
    }

    /// <summary>A web server of the test's own: terrain lists and files, and a picture for all else.</summary>
    class Server : IDisposable
    {
        readonly System.Net.HttpListener listener = new System.Net.HttpListener();
        public readonly List<string> Asked = new List<string>();
        public readonly string Url;
        public Action Meanwhile;

        public Server()
        {
            for (int port = 18080;; port++)
            {
                try
                {
                    Url = "http://127.0.0.1:" + port + "/";
                    listener.Prefixes.Clear();
                    listener.Prefixes.Add(Url);
                    listener.Start();
                    break;
                }
                catch (Exception)
                {
                    if (port > 18180)
                        throw;
                }
            }

            new System.Threading.Thread(Answer) {IsBackground = true}.Start();
        }

        void Answer()
        {
            try
            {
                while (true)
                {
                    var call = listener.GetContext();
                    var path = call.Request.RawUrl;
                    Asked.Add(path);
                    if (Meanwhile != null)
                        Meanwhile();
                    var body = Body(path);
                    call.Response.OutputStream.Write(body, 0, body.Length);
                    call.Response.Close();
                }
            }
            catch (Exception)
            {
                // The test has ended.
            }
        }

        static byte[] Body(string path)
        {
            if (path == "/SRTM1/")
                return Encoding.ASCII.GetBytes("<a href=\"S42E022.hgt.zip\">x</a>");
            if (path == "/SRTM3/")
                return Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 9).Select(i => "<a href=\"Part" + i + "/\">x</a>")));
            if (path.StartsWith("/SRTM3/Part"))
                return Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 4300).Select(i => "<a href=\"N" + path[11] + i + ".hgt.zip\">x</a>")));
            if (path.EndsWith("S42E022.hgt.zip"))
            {
                var height = new byte[1201 * 1201 * 2];
                for (int i = 1; i < height.Length; i += 2)
                    height[i] = 9;
                var file = new MemoryStream();
                using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true))
                using (var entry = zip.CreateEntry("S42E022.hgt").Open())
                    entry.Write(height, 0, height.Length);
                return file.ToArray();
            }

            return Encoding.ASCII.GetBytes("a picture");
        }

        public void Dispose()
        {
            listener.Close();
        }
    }

    /// <summary>A picture is its bytes: these tests ask which one came, not how it looks.</summary>
    class Pictures : PureImageProxy
    {
        class Picture : PureImage
        {
            public override void Dispose()
            {
            }
        }

        public override PureImage FromStream(Stream stream)
        {
            return new Picture();
        }

        public override bool Save(Stream stream, PureImage image)
        {
            return true;
        }
    }

    /// <summary>Mission Planner's own store, which counts what it is asked.</summary>
    class Store : PureImageCache
    {
        public int Asked;
        public int Stored;

        bool PureImageCache.PutImageToCache(byte[] tile, int type, GPoint pos, int zoom)
        {
            Stored++;
            Asked++;
            return true;
        }

        PureImage PureImageCache.GetImageFromCache(int type, GPoint pos, int zoom)
        {
            Asked++;
            return null;
        }

        int PureImageCache.DeleteOlderThan(DateTime date, int? type)
        {
            return 0;
        }

        bool PureImageCache.CheckImageFromCache(int type, GPoint pos, int zoom)
        {
            return false;
        }
    }

    /// <summary>A map of the internet's, which answers from memory.</summary>
    class Online : GMapProvider
    {
        static string next;
        static readonly Dictionary<string, Online> all = new Dictionary<string, Online>();
        readonly string name = next;
        readonly Guid id = Guid.NewGuid();
        public int Asked;
        public bool Down;
        public System.Threading.ManualResetEvent Gate;
        public int Size;
        public GMapProvider Under;
        public PureProjection Kind = MercatorProjection.Instance;

        public static Online Named(string name)
        {
            next = name;
            if (!all.ContainsKey(name))
                all[name] = new Online();
            all[name].Asked = 0;
            all[name].Down = false;
            all[name].Gate = null;
            return all[name];
        }

        public override Guid Id
        {
            get { return id; }
        }

        public override string Name
        {
            get { return name; }
        }

        public override PureProjection Projection
        {
            get { return Kind; }
        }

        public override GMapProvider[] Overlays
        {
            get { return Under == null ? new GMapProvider[] {this} : new[] {Under, this}; }
        }

        public override PureImage GetTileImage(GPoint pos, int zoom)
        {
            Asked++;
            if (Gate != null)
                Gate.WaitOne();
            if (Down)
                throw new Exception("no internet");
            var words = string.Format("{0} {1}/{2}/{3}", name, zoom, pos.X, pos.Y);
            return TileImageProxy.FromArray(Encoding.ASCII.GetBytes(words.PadRight(Size)));
        }
    }
}
