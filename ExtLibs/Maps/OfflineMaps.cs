using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.Projections;
using log4net;
using MissionPlanner.Utilities;

namespace MissionPlanner.Maps
{
    /// <summary>
    /// The maps on the user's drives, as one map: the ticked sources over each other. It is in none of
    /// Mission Planner's lists of maps, which are the internet's.
    /// </summary>
    public class OfflineMaps : GMapProvider
    {
        static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        const string HiddenKey = "OfflineMapsHidden";

        public static readonly OfflineMaps Instance = new OfflineMaps();

        readonly Guid id = new Guid("0d0a3f0e-5d0c-4f0c-9b57-7a1f5a0c6d2e");
        readonly object locker = new object();
        volatile OfflineSource[] sources = new OfflineSource[0];
        volatile GMapProvider[] shown = new GMapProvider[0];
        Dictionary<string, MBTiles> files = new Dictionary<string, MBTiles>();
        bool anyDrive;
        Thread watcher;

        OfflineMaps()
        {
            OnDisk = true;
            MaxZoom = null;
            Copyright = "";
        }

        /// <summary>
        /// The sources there are, which of them are shown, or whether there is a drive at all, have changed. It
        /// comes from any thread.
        /// </summary>
        public event Action Changed;

        /// <summary>Every source on the drives, the one drawn on top first: layers, then full maps, by name.</summary>
        public OfflineSource[] Sources
        {
            get { return sources; }
        }

        public bool Hidden(string name)
        {
            return HiddenNames().Contains(name);
        }

        // No folder's name can hold the sign between them.
        static List<string> HiddenNames()
        {
            return (Settings.Instance[HiddenKey] ?? "").Split(new[] {'/'}, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        public void Show(string name, bool show)
        {
            lock (locker)
            {
                var names = HiddenNames();
                names.Remove(name);
                if (!show)
                    names.Add(name);
                Settings.Instance[HiddenKey] = string.Join("/", names);
                Arrange();
            }

            Tell();
        }

        /// <summary>Looks at the drives. True if there is anything new, or anything gone.</summary>
        public bool Refresh()
        {
            lock (locker)
            {
                // A file is opened anew when it has changed, and one that cannot be read is not tried again.
                var found = new Dictionary<string, MBTiles>();
                var folders = new Dictionary<string, List<MBTiles>>();
                foreach (var maps in MapDrives.Folders())
                foreach (var folder in Inside(maps, Directory.GetDirectories))
                foreach (var path in Inside(folder, at => Directory.GetFiles(at, "*.mbtiles")))
                {
                    var info = new FileInfo(path);
                    MBTiles map;
                    string key;
                    try
                    {
                        key = path + "/" + info.Length + "/" + info.LastWriteTimeUtc.Ticks;
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    if (!files.TryGetValue(key, out map))
                        map = MBTiles.Open(path);
                    found[key] = map;
                    if (map == null)
                        continue;
                    var name = Path.GetFileName(folder);
                    if (!folders.ContainsKey(name))
                        folders[name] = new List<MBTiles>();
                    folders[name].Add(map);
                }

                var drive = MapDrives.AnyDrive;
                if (drive == anyDrive && found.Count == files.Count && found.Keys.All(files.ContainsKey))
                    return false;
                anyDrive = drive;
                files = found;
                sources = folders.Select(folder => OfflineSource.Of(folder.Key, folder.Value.ToArray()))
                    .OrderByDescending(source => source.Layer).ThenBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                Arrange();
            }

            Tell();
            return true;
        }

        // A Mac leaves a file of its own beside each that it writes, with a dot before the name.
        static IEnumerable<string> Inside(string folder, Func<string, string[]> what)
        {
            try
            {
                return what(folder).Where(path => !Path.GetFileName(path).StartsWith(".")).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            }
            catch (IOException)
            {
                return new string[0];
            }
            catch (UnauthorizedAccessException)
            {
                return new string[0];
            }
        }

        void Arrange()
        {
            var ticked = sources.Where(source => !Hidden(source.Name)).ToArray();
            Copyright = string.Join("; ", ticked.SelectMany(source => source.Credits).Distinct());
            shown = ticked.Reverse().ToArray<GMapProvider>();
        }

        void Tell()
        {
            GMaps.Instance.MemoryCache.Clear();
            var changed = Changed;
            if (changed != null)
                changed();
        }

        /// <summary>Looks at the drives every 2 s from now on.</summary>
        public void Watch()
        {
            if (watcher != null)
                return;
            watcher = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        Refresh();
                    }
                    catch (Exception ex)
                    {
                        log.Error(ex);
                    }

                    Thread.Sleep(2000);
                }
            }) {IsBackground = true, Name = "Offline maps"};
            watcher.Start();
        }

        public override Guid Id
        {
            get { return id; }
        }

        public override string Name
        {
            get { return "Offline maps"; }
        }

        public override PureProjection Projection
        {
            get { return MercatorProjection.Instance; }
        }

        /// <summary>What is drawn, from the bottom up.</summary>
        public override GMapProvider[] Overlays
        {
            get { return shown; }
        }

        public override PureImage GetTileImage(GPoint pos, int zoom)
        {
            return null;
        }
    }

    /// <summary>One source: every map file in the folders of one name.</summary>
    public class OfflineSource : GMapProvider
    {
        // The map library knows a map by its Id, and asks for it before a constructor of ours runs. So the
        // name is set first, and each name has one source for as long as the program runs.
        static string next;
        static readonly Dictionary<string, OfflineSource> all = new Dictionary<string, OfflineSource>();
        readonly string name = next;
        readonly Guid id = IdOf(next);
        volatile MBTiles[] files = new MBTiles[0];

        OfflineSource()
        {
            OnDisk = true;
        }

        static Guid IdOf(string name)
        {
            using (var hash = SHA256.Create())
                return new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes("offline map " + name)).Take(16).ToArray());
        }

        internal static OfflineSource Of(string name, MBTiles[] files)
        {
            lock (all)
            {
                next = name;
                if (!all.ContainsKey(name))
                    all[name] = new OfflineSource();
                var source = all[name];
                source.files = files;
                return source;
            }
        }

        public override bool Layer
        {
            get { return files.Any(file => file.Layer); }
        }

        public override int SharpestAt(GPoint pos, int zoom)
        {
            return files.Where(file => file.Covers(zoom, pos.X, pos.Y)).Select(file => file.MaxZoom).DefaultIfEmpty(0).Max();
        }

        public IEnumerable<string> Credits
        {
            get { return files.Select(file => file.Credit).Where(credit => credit != "").Distinct(); }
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
            get { return MercatorProjection.Instance; }
        }

        public override GMapProvider[] Overlays
        {
            get { return new GMapProvider[] {this}; }
        }

        public override PureImage GetTileImage(GPoint pos, int zoom)
        {
            foreach (var file in files)
            {
                var picture = file.Read(zoom, pos.X, pos.Y);
                if (picture != null)
                    return TileImageProxy.FromArray(picture);
            }

            return null;
        }
    }
}
