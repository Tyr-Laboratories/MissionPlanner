using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GMap.NET;
using GMap.NET.Projections;
using log4net;

namespace MissionPlanner.Maps
{
    /// <summary>
    /// A map in one file: MBTiles 1.3 (https://github.com/mapbox/mbtiles-spec), a SQLite database of
    /// pictures. It is opened for each read and closed again, so its drive can go at any time.
    /// </summary>
    public class MBTiles
    {
        static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // SQLite is Mono's own library, found by its name, since Windows' .NET has none to build with.
        static readonly Type sqlite = Find();

        static Type Find()
        {
            try
            {
                return Assembly.Load("Mono.Data.Sqlite, Version=4.0.0.0, Culture=neutral, PublicKeyToken=0738eb9f132ed756")
                    .GetType("Mono.Data.Sqlite.SqliteConnection");
            }
            catch (IOException)
            {
                return null;
            }
        }

        internal static void Give(IDbCommand command, string name, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        public static bool Available
        {
            get { return sqlite != null; }
        }

        /// <summary>
        /// The file is attached under the name "map". To open it by its own path would not do for every name:
        /// Mono takes a comma in it for the path's end.
        /// </summary>
        public static IDbConnection Connect(string path, bool write)
        {
            var connection = (IDbConnection) Activator.CreateInstance(sqlite);
            try
            {
                connection.ConnectionString = "Data Source=:memory:;Version=3;Pooling=False;Read Only=" + !write;
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "attach @path as map";
                    Give(command, "@path", path);
                    command.ExecuteNonQuery();
                }

                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        public readonly string Path;

        /// <summary>Drawn over full maps, as rivers or borders are.</summary>
        public readonly bool Layer;

        /// <summary>Whom the map's owner wants named, in plain text.</summary>
        public readonly string Credit = "";

        /// <summary>Which of Mission Planner's own maps it was saved from. Null for any other file.</summary>
        public readonly string Source;

        public readonly int MinZoom;
        public readonly int MaxZoom;
        readonly RectLatLng? bounds;
        bool failed;

        /// <summary>The file's map, or null if it is none that can be read.</summary>
        public static MBTiles Open(string path)
        {
            try
            {
                return new MBTiles(path);
            }
            catch (Exception ex)
            {
                log.Info("no map in " + path + ": " + ex.Message);
                return null;
            }
        }

        MBTiles(string path)
        {
            Path = path;
            using (var db = Connect(path, false))
            {
                var words = new Dictionary<string, string>();
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "select name, value from metadata";
                    using (var row = command.ExecuteReader())
                        while (row.Read())
                            words[Convert.ToString(row[0])] = Convert.ToString(row[1]);
                }

                string word;
                Layer = words.TryGetValue("type", out word) && word == "overlay";
                if (words.TryGetValue("attribution", out word))
                    Credit = WebUtility.HtmlDecode(Regex.Replace(word, "<[^>]*>", "")).Trim();
                words.TryGetValue(MBTilesWriter.SourceKey, out Source);
                MinZoom = Number(db, "select min(zoom_level) from tiles");
                MaxZoom = Number(db, "select max(zoom_level) from tiles");
                if (words.TryGetValue("bounds", out word))
                    bounds = Bounds(word);
            }
        }

        static int Number(IDbConnection db, string sql)
        {
            using (var command = db.CreateCommand())
            {
                command.CommandText = sql;
                return Convert.ToInt32(command.ExecuteScalar());
            }
        }

        static RectLatLng? Bounds(string word)
        {
            var parts = word.Split(',');
            var sides = new double[4];
            if (parts.Length != 4)
                return null;
            for (int i = 0; i < 4; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out sides[i]))
                    return null;
            if (sides[0] >= sides[2] || sides[1] >= sides[3])
                return null;
            return RectLatLng.FromLTRB(sides[0], sides[3], sides[2], sides[1]);
        }

        /// <summary>
        /// Whether the place is in the area that the file is for. Its first zooms show far more than that, since
        /// one picture there is as large as a country.
        /// </summary>
        public bool Covers(int zoom, long x, long y)
        {
            if (bounds == null)
                return true;
            var map = MercatorProjection.Instance;
            var from = map.FromPixelToLatLng(x * 256, y * 256, zoom);
            var to = map.FromPixelToLatLng((x + 1) * 256, (y + 1) * 256, zoom);
            return from.Lng <= bounds.Value.Right && to.Lng >= bounds.Value.Left &&
                   to.Lat <= bounds.Value.Top && from.Lat >= bounds.Value.Bottom;
        }

        /// <summary>The picture at this place, or null. The rows are Mission Planner's, from the north.</summary>
        public byte[] Read(int zoom, long x, long y)
        {
            return Ask(zoom, x, y, "tile_data") as byte[];
        }

        public bool Has(int zoom, long x, long y)
        {
            return Ask(zoom, x, y, "1") != null;
        }

        object Ask(int zoom, long x, long y, string what)
        {
            if (zoom < MinZoom || zoom > MaxZoom)
                return null;
            try
            {
                using (var db = Connect(Path, false))
                    return Ask(db, zoom, x, y, what);
            }
            catch (Exception ex)
            {
                // The drive has gone, or the file is damaged here. Said once: a map asks for many pictures.
                if (!failed)
                    log.Info("a picture could not be read from " + Path + ": " + ex.Message);
                failed = true;
                return null;
            }
        }

        internal static object Ask(IDbConnection db, int zoom, long x, long y, string what)
        {
            using (var command = db.CreateCommand())
            {
                command.CommandText = string.Format(CultureInfo.InvariantCulture,
                    "select {0} from tiles where zoom_level = {1} and tile_column = {2} and tile_row = {3}", what, zoom, x,
                    Row(zoom, y));
                return command.ExecuteScalar();
            }
        }

        /// <summary>The standard counts the rows from the south.</summary>
        internal static long Row(int zoom, long y)
        {
            return (1L << zoom) - 1 - y;
        }
    }

    /// <summary>
    /// A new MBTiles file. It has another name until Finish, so that a drive which goes in the middle leaves
    /// no half map, and no file that was there before is touched.
    /// </summary>
    public class MBTilesWriter : IDisposable
    {
        public const string Part = ".part";
        internal const string SourceKey = "missionplanner_source";
        const int Batch = 1 << 20;

        public readonly string Path;
        readonly IDbConnection db;
        IDbTransaction batch;
        int left = Batch;
        int min = int.MaxValue;
        int max = int.MinValue;
        string format;
        readonly Dictionary<string, string> words = new Dictionary<string, string>();

        public MBTilesWriter(string path, string name, string source, RectLatLng area, bool layer, string credit)
        {
            Path = path;
            File.Delete(path + Part);
            db = MBTiles.Connect(path + Part, true);
            try
            {
                // SQLite's care for a write that is cut off is not needed: such a file is thrown away.
                Do("pragma map.journal_mode = memory");
                Do("pragma map.synchronous = off");
                Do("create table map.metadata (name text, value text)");
                Do("create table map.tiles (zoom_level integer, tile_column integer, tile_row integer, tile_data blob)");
                Do("create unique index map.tile_index on tiles (zoom_level, tile_column, tile_row)");
                batch = db.BeginTransaction();
            }
            catch
            {
                Dispose();
                throw;
            }

            words["name"] = name;
            words["type"] = layer ? "overlay" : "baselayer";
            words["version"] = "1";
            words["attribution"] = WebUtility.HtmlEncode(credit ?? "");
            words[SourceKey] = source;
            words["bounds"] = string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", area.Left, area.Bottom, area.Right, area.Top);
        }

        /// <summary>The file's size on the drive so far.</summary>
        public long Size
        {
            get { return new FileInfo(Path + Part).Length; }
        }

        public bool Has(int zoom, long x, long y)
        {
            return MBTiles.Ask(db, zoom, x, y, "1") != null;
        }

        /// <summary>True each time that the pictures so far were written out, about every megabyte.</summary>
        public bool Add(int zoom, long x, long y, byte[] picture)
        {
            using (var command = db.CreateCommand())
            {
                command.Transaction = batch;
                command.CommandText = "insert or ignore into tiles values (@z, @x, @y, @p)";
                MBTiles.Give(command, "@z", zoom);
                MBTiles.Give(command, "@x", x);
                MBTiles.Give(command, "@y", MBTiles.Row(zoom, y));
                MBTiles.Give(command, "@p", picture);
                command.ExecuteNonQuery();
            }

            min = Math.Min(min, zoom);
            max = Math.Max(max, zoom);
            format = format ?? (picture.Length > 1 && picture[0] == 0xff && picture[1] == 0xd8 ? "jpg" : "png");
            left -= picture.Length;
            if (left > 0)
                return false;
            batch.Commit();
            batch = db.BeginTransaction();
            left = Batch;
            return true;
        }

        /// <summary>Gives the file its name, once all of it is on the drive.</summary>
        public void Finish()
        {
            words["minzoom"] = min.ToString(CultureInfo.InvariantCulture);
            words["maxzoom"] = max.ToString(CultureInfo.InvariantCulture);
            words["format"] = format;
            foreach (var word in words)
                using (var command = db.CreateCommand())
                {
                    command.Transaction = batch;
                    command.CommandText = "insert into metadata values (@n, @v)";
                    MBTiles.Give(command, "@n", word.Key);
                    MBTiles.Give(command, "@v", word.Value);
                    command.ExecuteNonQuery();
                }

            batch.Commit();
            batch = null;
            db.Dispose();
            sync();
            File.Move(Path + Part, Path);
            sync();
        }

        /// <summary>Waits until the system has written everything to its drives.</summary>
        [DllImport("libc")]
        internal static extern void sync();

        public void Dispose()
        {
            try
            {
                db.Dispose();
                File.Delete(Path + Part);
            }
            catch (Exception)
            {
                // The drive has gone, and the file with it. The next one there is deleted by its name.
            }
        }

        void Do(string sql)
        {
            using (var command = db.CreateCommand())
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }
    }
}
