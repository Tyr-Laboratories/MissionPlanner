using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// The drives that hold maps and terrain, each in its folder Maps. The setting OfflineMapDrives
    /// names the folder that the system mounts drives in, such as /media/user. With no such setting
    /// there are none, and nothing here is used.
    /// </summary>
    public static class MapDrives
    {
        public static bool Enabled
        {
            get { return !string.IsNullOrEmpty(Settings.Instance["OfflineMapDrives"]); }
        }

        public static bool AnyDrive
        {
            get { return Drives().Length > 0; }
        }

        static string[] folders = new string[0];
        static Stopwatch looked;
        static readonly object locker = new object();

        /// <summary>
        /// The folder Maps of each drive that has one. Terrain asks for it with every height it has not
        /// got, so it is looked up every 2 s at the most.
        /// </summary>
        public static string[] Folders()
        {
            lock (locker)
            {
                if (looked == null || looked.ElapsedMilliseconds > 2000)
                {
                    folders = Drives().Select(drive => Path.Combine(drive, "Maps")).Where(Directory.Exists).ToArray();
                    looked = Stopwatch.StartNew();
                }

                return folders;
            }
        }

        public static void LookAgain()
        {
            lock (locker)
                looked = null;
        }

        /// <summary>
        /// The folder Maps that new maps go to: the first that is there, else the first drive's, which may
        /// not be there yet. Null with no drive.
        /// </summary>
        public static string ForWriting()
        {
            LookAgain();
            return Folders().FirstOrDefault() ?? Drives().Select(drive => Path.Combine(drive, "Maps")).FirstOrDefault();
        }

        static string[] Drives()
        {
            try
            {
                return Enabled
                    ? Directory.GetDirectories(Settings.Instance["OfflineMapDrives"]).OrderBy(drive => drive, StringComparer.Ordinal).ToArray()
                    : new string[0];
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
    }
}
