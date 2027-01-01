using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class PluginTests
    {
        // A plugin as a user writes it: a file in the folder of the plugins.
        const string Users = @"
using System.Drawing;
using System.Windows.Forms;

public class UsersPlugin : MissionPlanner.Plugin.Plugin
{
    public override string Name => ""a user's plugin"";
    public override string Version => ""1"";
    public override string Author => ""a user"";
    public override bool Init() => true;
    public override bool Loaded()
    {
        Host.FDMenuMap.Items.Add(new ToolStripMenuItem(""a user's item"", new Bitmap(16, 16)));
        return true;
    }
    public override bool Exit() => true;
}";

        static Running program;
        static string said;

        [ClassInitialize]
        public static void Start(TestContext context)
        {
            // a folder of its own, since a user's plugin is beside the program
            var folder = Running.Folder + "-user";
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
            App.Run("cp", "-al " + Running.Folder + " " + folder);
            Directory.CreateDirectory(folder + "/plugins");
            File.WriteAllText(folder + "/plugins/users.cs", Users);
            program = new Running("plugins", folder);
            said = program.Ready();
        }

        [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
        public static void End() => program.Kill();

        [TestMethod]
        public void EachLibraryLoads()
        {
            var loaded = Regex.Matches(said, "^plugin (.*)$", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
            var missing = new[] { "FaceMap", "MavlinkMessagePlugin", "MissionPlanner.Gridv2", "MissionPlanner.SimpleGrid",
                "MissionPlanner.Stats", "opendroneid", "TerrainMakerPlugin", "TrackerHome" }.Except(loaded);
            Assert.AreEqual("", string.Join(", ", missing));
            Assert.IsFalse(said.Contains("Failed to load plugin"));
        }

        // MavlinkMessagePlugin has none.
        [DataTestMethod]
        [DataRow("SimpleGrid", "Grid")]
        [DataRow("Survey (Gridv2)", "Survey (Gridv2)")]
        [DataRow("Face Map", "FaceMap")]
        [DataRow("Make Terrain DAT", "Terrain DAT")]
        [DataRow("Obtain From Module", "")]
        [DataRow("Stats", "Browse For Folder")]
        [DataRow("Drone ID", "OpenDroneID_UI")]
        public void EachOpensItsWindow(string plugin, string window) =>
            StringAssert.Contains(said, "\nopened by " + plugin + ": " + window + "\n");

        [TestMethod]
        public void AUsersPluginLoads() => StringAssert.Contains(said, "\nusers item\n");
    }
}
