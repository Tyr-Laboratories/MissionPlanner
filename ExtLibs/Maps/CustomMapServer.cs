using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.Projections;

namespace MissionPlanner.Maps
{
    /// <summary>
    /// A map server of the user's, by the address they give in the settings: the usual form, with {z}, {x}
    /// and {y} where the numbers go.
    /// </summary>
    public class CustomMapServer : GMapProvider
    {
        public static readonly CustomMapServer Instance;

        /// <summary>The address, or an empty text. Use changes it.</summary>
        public static string Url = "";

        CustomMapServer()
        {
            MaxZoom = 24;
        }

        static CustomMapServer()
        {
            Instance = new CustomMapServer();

            // Mission Planner's store finds a map by this list, which the map library keeps to itself.
            var field = typeof(GMapProviders).GetField("DbHash", BindingFlags.Static | BindingFlags.NonPublic);
            ((Dictionary<int, GMapProvider>) field.GetValue(null)).Add(Instance.DbId, Instance);
        }

        /// <summary>What an address lacks, or null if it can be used. None at all can be.</summary>
        public static string Missing(string url)
        {
            if (url == "")
                return null;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return "The address needs to start with http:// or https://";
            var missing = new[] {"{z}", "{x}", "{y}"}.Where(word => !url.Contains(word)).ToArray();
            if (missing.Length == 0)
                return null;
            return "The address needs " + (missing.Length == 1
                       ? missing[0]
                       : string.Join(", ", missing.Take(missing.Length - 1)) + " and " + missing.Last());
        }

        /// <summary>
        /// Takes a new address, and forgets the pictures of the old one's server, also those that wait for the
        /// disk, which takes only a few a second.
        /// </summary>
        public static void Use(string url)
        {
            if (url == Url)
                return;
            Url = url;
            GMaps.Instance.CancelTileCaching();
            GMaps.Instance.MemoryCache.Clear();
            var stored = Path.Combine(MyImageCache.Instance.CacheLocation, Instance.Name);
            if (Directory.Exists(stored))
                Directory.Delete(stored, true);
        }

        readonly Guid id = new Guid("5a7d3a34-0b5b-4d3c-9a0e-6f3b1b7f2c11");

        public override Guid Id
        {
            get { return id; }
        }

        public override string Name
        {
            get { return "Custom Map Server"; }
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
            var url = Url;
            if (url == "")
                throw new Exception("No map server is set. Add one in Config > Planner");
            var image = GetTileImageUsingHttp(url.Replace("{z}", zoom.ToString()).Replace("{x}", pos.X.ToString()).Replace("{y}", pos.Y.ToString()));
            if (url != Url)
                throw new Exception("The map server has another address now");
            return image;
        }
    }
}
