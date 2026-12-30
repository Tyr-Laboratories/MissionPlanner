using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.Projections;
using log4net;
using MissionPlanner.Utilities;

namespace MissionPlanner.Maps
{
    /// <summary>
    /// One prefetch of an online map to the user's drive: a new file in the map's own folder, or one for each
    /// map that it is made of. What the drive has already is left out.
    /// </summary>
    public class MapPrefetch : IDisposable
    {
        static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>A drive with less room than this is full: the file still needs some to be finished.</summary>
        public const long Spare = 32L << 20;

        // FAT32 has no larger files.
        const long LargestFile = 3900L << 20;
        const int MostSquares = 16;

        class Layer
        {
            public GMapProvider Map;
            public string Source;
            public bool Stored;
            public bool Over;
            public string Folder;
            public List<MBTiles> There;
            public MBTilesWriter Writer;
        }

        readonly string drive;
        readonly string maps;
        readonly DateTime now;
        readonly RectLatLng[] areas;

        // A picture can still be on its way when the user stops the prefetch. So what follows, and the files,
        // are used under this lock alone, and no picture is taken once the prefetch has ended.
        readonly object locker = new object();
        readonly List<Layer> layers = new List<Layer>();
        readonly HashSet<string> wanted = new HashSet<string>();
        int saved;
        bool ended;
        bool full;
        string lost;
        string terrain = "";

        /// <summary>
        /// Whether a map goes to a drive at all. The file's form knows the usual projection alone, so a map in
        /// another one is prefetched as if there were no drives.
        /// </summary>
        public static bool Possible(GMapProvider map)
        {
            return MapDrives.Enabled && map.Overlays.All(layer => layer.Projection is MercatorProjection);
        }

        /// <summary>Null with no drive.</summary>
        public static MapPrefetch Start(GMapProvider map, IEnumerable<RectLatLng> areas, DateTime now)
        {
            var maps = MapDrives.ForWriting();
            return maps == null ? null : new MapPrefetch(map, areas, maps, now);
        }

        MapPrefetch(GMapProvider map, IEnumerable<RectLatLng> areas, string maps, DateTime now)
        {
            this.areas = areas.ToArray();
            this.maps = maps;
            this.now = now;
            drive = Path.GetDirectoryName(maps);
            try
            {
                var overlays = map.Overlays;
                foreach (var layer in overlays)
                {
                    // Mission Planner's store mixes the servers of such a map, but for CustomMapServer.
                    var server = Server(layer);
                    var made = new Layer
                    {
                        Map = layer, Source = layer.Name + (server == null ? "" : " " + Fingerprint(server)),
                        Stored = server == null || layer == CustomMapServer.Instance, Over = layer != overlays[0]
                    };
                    Find(made);
                    layers.Add(made);
                }

                DeleteParts(Path.Combine(maps, "Terrain"));
                full = Room(drive) < Spare;
            }
            catch (Exception ex)
            {
                Lose(ex);
            }
        }

        // The server that the user gave, for a map that has one: its name is the same for any server.
        static string Server(GMapProvider map)
        {
            var box = map as MapboxUser;
            return map is CustomMapServer ? CustomMapServer.Url
                : map is WMSProvider ? WMSProvider.CustomWMSURL + " " + WMSProvider.szWmsLayer
                : map is WMTSProvider ? WMTSProvider.CustomWMTSURL + " " + WMTSProvider.LayerName
                : box != null ? box.UserName + " " + box.StyleId : null;
        }

        // Tells one server from another without giving the address, which can hold a key.
        static string Fingerprint(string server)
        {
            using (var hash = SHA256.Create())
                return string.Concat(hash.ComputeHash(Encoding.UTF8.GetBytes(server)).Take(8).Select(b => b.ToString("x2")));
        }

        void Lose(Exception ex)
        {
            log.Error(ex);
            lost = Directory.Exists(drive)
                ? "The USB drive cannot be written to: " + ex.Message.Split('\r', '\n')[0].TrimEnd('.') + "."
                : "The USB drive has gone.";
        }

        static void DeleteParts(string folder)
        {
            if (Directory.Exists(folder))
                foreach (var part in Directory.GetFiles(folder, "*" + MBTilesWriter.Part))
                    File.Delete(part);
        }

        // The folder whose files came from this map, whatever its name is now. Else the one with the map's
        // name, or that name and a number if another server's files are in it.
        void Find(Layer layer)
        {
            var folders = Directory.Exists(maps) ? Directory.GetDirectories(maps) : new string[0];
            var files = folders.ToDictionary(folder => folder,
                folder => Directory.GetFiles(folder, "*.mbtiles").Where(path => !Path.GetFileName(path).StartsWith("."))
                    .Select(MBTiles.Open).Where(file => file != null).ToList());
            layer.Folder = files.Where(folder => folder.Value.Any(file => file.Source == layer.Source)).Select(folder => folder.Key).FirstOrDefault();
            var name = string.Concat(layer.Map.Name.Select(letter => "\"*/:<>?\\|".IndexOf(letter) < 0 ? letter : '_'));
            for (int i = 1; layer.Folder == null; i++)
            {
                var folder = Path.Combine(maps, i == 1 ? name : name + " " + i);
                if (!files.ContainsKey(folder) || files[folder].All(file => file.Source == null))
                    layer.Folder = folder;
            }

            layer.There = files.ContainsKey(layer.Folder) ? files[layer.Folder] : new List<MBTiles>();
            DeleteParts(layer.Folder);
        }

        /// <summary>The drive is full or has gone, or the prefetch has ended, and nothing more is taken.</summary>
        public bool Stopped
        {
            get
            {
                lock (locker)
                    return ended || full || lost != null;
            }
        }

        /// <summary>Gets the picture at this place, in each layer. True if the drive has them all.</summary>
        public bool Save(int zoom, GPoint pos)
        {
            bool first;
            lock (locker)
                first = !Stopped && wanted.Add(zoom + "/" + pos.X + "/" + pos.Y);
            var all = layers.All(layer => Save(layer, zoom, pos));
            lock (locker)
                if (first && all)
                    saved++;
            return all;
        }

        bool Save(Layer layer, int zoom, GPoint pos)
        {
            // The download is outside the lock, since the end does not wait for it.
            byte[] picture = null;
            return Under(() => Has(layer, zoom, pos)) || !Stopped && (picture = Fetch(layer, zoom, pos)) != null && Under(() => Add(layer, zoom, pos, picture));
        }

        bool Under(Func<bool> what)
        {
            lock (locker)
            {
                if (Stopped)
                    return false;
                try
                {
                    return what();
                }
                catch (Exception ex)
                {
                    Lose(ex);
                    return false;
                }
            }
        }

        static bool Has(Layer layer, int zoom, GPoint pos)
        {
            return layer.Writer != null && layer.Writer.Has(zoom, pos.X, pos.Y) || layer.There.Any(file => file.Has(zoom, pos.X, pos.Y));
        }

        bool Add(Layer layer, int zoom, GPoint pos, byte[] picture)
        {
            if (layer.Writer == null)
                layer.Writer = New(layer);
            if (layer.Writer.Add(zoom, pos.X, pos.Y, picture))
            {
                full = Room(drive) < Spare;
                if (layer.Writer.Size > LargestFile)
                    Close(layer);
            }

            return true;
        }

        /// <summary>
        /// The room on the drive that a folder is on, from the system: Mono's DriveInfo gives its own disk's
        /// for any folder, and leaves some drives out.
        /// </summary>
        public static long Room(string folder)
        {
            // On a 64 bit Linux every number is of 8 bytes, the second is a block's size and the fifth the free blocks.
            var numbers = new ulong[32];
            if (statvfs(folder, numbers) != 0)
                throw new IOException("no drive at " + folder);
            return (long) (numbers[1] * numbers[4]);
        }

        [DllImport("libc")]
        static extern int statvfs(string path, [Out] ulong[] numbers);

        // What Mission Planner has on its disk is not downloaded again, and the user can have set it to use
        // that alone.
        static byte[] Fetch(Layer layer, int zoom, GPoint pos)
        {
            var map = layer.Map;
            if (map.InvertedAxisY)
                pos = new GPoint(pos.X, map.Projection.GetTileMatrixMaxXY(zoom).Height - pos.Y);
            try
            {
                using (var image = (layer.Stored ? GMaps.Instance.PrimaryCache.GetImageFromCache(map.DbId, pos, zoom) : null) ??
                                   (GMaps.Instance.Mode == AccessMode.CacheOnly ? null : map.GetTileImage(pos, zoom)))
                    return image == null ? null : image.Data.ToArray();
            }
            catch (Exception ex)
            {
                log.Info(map.Name + " " + zoom + "/" + pos.X + "/" + pos.Y + ": " + ex.Message);
                return null;
            }
        }

        MBTilesWriter New(Layer layer)
        {
            Directory.CreateDirectory(layer.Folder);
            var name = "Prefetch " + now.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);
            var path = Path.Combine(layer.Folder, name + ".mbtiles");
            for (int i = 2; File.Exists(path); i++)
                path = Path.Combine(layer.Folder, name + " " + i + ".mbtiles");
            return new MBTilesWriter(path, layer.Map.Name, layer.Source, areas.Aggregate(RectLatLng.Union), layer.Over, layer.Map.Copyright);
        }

        static void Close(Layer layer)
        {
            layer.Writer.Finish();
            layer.There.Add(MBTiles.Open(layer.Writer.Path));
            layer.Writer = null;
        }

        /// <summary>Ends the files, and waits until all of them is on the drive.</summary>
        public void Finish()
        {
            lock (locker)
            {
                ended = true;
                try
                {
                    if (lost == null)
                        foreach (var layer in layers.Where(layer => layer.Writer != null))
                            Close(layer);
                }
                catch (Exception ex)
                {
                    Lose(ex);
                }
            }

            MapDrives.LookAgain();
        }

        /// <summary>
        /// Saves the terrain of the areas too, since the aircraft asks for it where the map is. It comes after
        /// Finish, so that it costs no picture whatever happens to it.
        /// </summary>
        public void Terrain(Func<bool> cancelled)
        {
            if (full || lost != null)
                return;
            var squares = new HashSet<string>();
            foreach (var area in areas)
                for (var lat = Math.Floor(area.Bottom); lat <= area.Top; lat++)
                for (var lng = Math.Floor(area.Left); lng <= area.Right; lng++)
                    if (squares.Count <= MostSquares)
                        squares.Add(srtm.FileOf(lat, lng));
            if (squares.Count > MostSquares)
            {
                terrain = " The area is too large for its terrain.";
                return;
            }

            // A square is smaller than the room that a drive needs to not be full.
            var folder = Path.Combine(maps, "Terrain");
            var had = 0;
            var why = "";
            foreach (var square in squares)
            {
                if (cancelled())
                    why = " Some of the terrain is missing, since you stopped it.";
                else if (Directory.Exists(drive) && Room(drive) < Spare)
                    why = " The drive is full, so some of the terrain is missing.";
                if (why != "")
                    break;
                if (srtm.Save(square, folder).GetAwaiter().GetResult())
                    had++;
            }

            MBTilesWriter.sync();
            terrain = why != "" ? why
                : had == squares.Count ? " So is the terrain."
                : had == 0 ? " The terrain could not be saved."
                : " Some of the terrain could not be saved.";
        }

        /// <summary>What came of it. The user can have stopped it before it had asked for every picture.</summary>
        public string Message(bool stopped)
        {
            lock (locker)
            {
                if (lost != null)
                    return lost + " What this prefetch had saved is lost.";
                if (full || stopped)
                    return string.Format(CultureInfo.InvariantCulture, "{0:N0} pictures are on the USB drive. ", saved) +
                           (full ? "The drive is full, so the rest is missing." : "The rest is missing, since you stopped it.");
                return string.Format(CultureInfo.InvariantCulture, "{0:N0} of {1:N0} pictures are on the USB drive.", saved, wanted.Count) +
                       (saved < wanted.Count ? " Prefetch the same area again for the rest." : "") + terrain;
            }
        }

        public void Dispose()
        {
            lock (locker)
            {
                ended = true;
                foreach (var layer in layers.Where(layer => layer.Writer != null))
                    layer.Writer.Dispose();
            }
        }
    }
}
