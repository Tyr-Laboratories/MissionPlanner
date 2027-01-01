using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using Org.BouncyCastle.Crypto.Parameters;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class LibraryTests
    {
        [TestMethod]
        public void HasThePagesAndNoExamplePlugins()
        {
            var types = typeof(MissionPlanner.MainV2).Assembly.GetTypes();
            Assert.IsTrue(types.Any(t => t.Name == "GridPlugin"));
            var plugins = types.Where(t => typeof(MissionPlanner.Plugin.Plugin).IsAssignableFrom(t) && !t.IsAbstract);
            // The second grid is ExtLibs/SimpleGrid, which the library takes in.
            Assert.AreEqual("MissionPlanner.Grid.GridPlugin,MissionPlanner.SimpleGrid.GridPlugin",
                string.Join(",", plugins.Select(t => t.FullName).OrderBy(n => n)));
        }

        // .NET gives each digit that a value has, and .NET Framework only those that are sure.
        [TestMethod]
        public void TheStatusTabShowsTheSureDigits()
        {
            var text = typeof(MissionPlanner.GCSViews.FlightData).GetMethod("StatusText", BindingFlags.NonPublic | BindingFlags.Static);
            var shown = new object[] { 8.4999998f, 0.1f, 0.1 + 0.2, 7, "Manual", null }.Select(value => text.Invoke(null, new[] { value }));
            CollectionAssert.AreEqual(new object[] { "8.5", "0.1", "0.3", "7", "Manual", null }, shown.ToArray());
        }

        // .NET has no BinaryFormatter any more. A form that has such an object in its resources does not open.
        [TestMethod]
        public void EachResourceLoads()
        {
            var failed = new List<string>();
            var count = 0;
            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll", SearchOption.AllDirectories))
            {
                Assembly library;
                try
                {
                    library = Assembly.LoadFrom(file);
                }
                catch (Exception e) when (e is BadImageFormatException || e is FileLoadException)
                {
                    // a native library, or one that .NET has itself
                    continue;
                }

                foreach (var name in library.GetManifestResourceNames().Where(name => name.EndsWith(".resources") && !name.StartsWith("Test.")))
                    using (var stream = library.GetManifestResourceStream(name))
                    using (var resources = new DeserializingResourceReader(stream))
                        for (var entry = resources.GetEnumerator(); entry.MoveNext(); count++)
                            try
                            {
                                _ = entry.Value;
                            }
                            catch (PlatformNotSupportedException)
                            {
                                failed.Add(name + " " + entry.Key);
                            }
            }

            Assert.IsTrue(count > 10000, count + " resources");
            Assert.AreEqual("", string.Join("\n", failed));
        }

        // The first key of RFC 8032. Setup's page Secure AP reads such a file.
        [TestMethod]
        public void AKeyForFirmwareComesFromItsSeed()
        {
            var key = SignedFW.GenerateKey(Convert.FromHexString("9D61B19DEFFD5A60BA844AF492EC2CC44449C5697B326919703BAC031CAE7F60"));
            Assert.AreEqual("D75A980182B10AB7D54BFED3C964073A0EE172F3DAA62325AF021A68F707511A",
                Convert.ToHexString(((Ed25519PublicKeyParameters) key.Public).GetEncoded()));
        }

        // A tone of 50 Hz on the X axis, and nothing on the others.
        [TestMethod]
        public void ASpectrogramShowsATone()
        {
            var file = Path.GetTempFileName();
            File.WriteAllLines(file, new[] { "FMT, 128, 89, FMT, BBnNZ, Type,Length,Name,Format,Columns", "FMT, 193, 31, ACC1, QQfff, TimeUS,SampleUS,AccX,AccY,AccZ" }
                .Concat(Enumerable.Range(0, 4096).Select(i => FormattableString.Invariant($"ACC1, {i * 1000}, {i * 1000}, {Math.Sin(2 * Math.PI * 50 * i / 1000):0.0000}, 0, 0"))));
            using (var log = new DFLogBuffer(file))
            {
                // 1000 Hz in 1024 steps, of which the lower half is shown, the lowest at the bottom
                var picture = Spectrogram.GenerateImage(log, out _, out _, "ACC1", "AccX").ToBitmap();
                Assert.AreEqual((16, 512), (picture.Width, picture.Height));
                foreach (var x in new[] { 0, 12 })
                {
                    Assert.AreEqual(System.Drawing.Color.FromArgb(191, 64, 64), picture.GetPixel(x, 511 - 51), "the tone");
                    Assert.AreEqual(System.Drawing.Color.FromArgb(128, 128, 128), picture.GetPixel(x, 100), "beside it");
                }
            }
        }
    }
}
