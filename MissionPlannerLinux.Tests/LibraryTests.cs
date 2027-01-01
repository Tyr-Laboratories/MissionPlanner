using System.Linq;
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
    }
}
