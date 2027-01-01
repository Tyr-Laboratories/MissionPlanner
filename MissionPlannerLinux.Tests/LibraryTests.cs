using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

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
    }
}
