using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class DesktopTests
    {
        static string Folder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;

        // The folder of a new user's programs does not exist yet.
        [TestMethod]
        public void SettingsAreTheUsers()
        {
            var before = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            foreach (var home in new[] { Folder(), Path.Combine(Folder(), "share") })
                try
                {
                    Environment.SetEnvironmentVariable("XDG_DATA_HOME", home);
                    Assert.AreEqual(home + "/Mission Planner/", Settings.GetDataDirectory());
                    Assert.AreEqual(home + "/Mission Planner/", Settings.GetUserDataDirectory());
                }
                finally
                {
                    Environment.SetEnvironmentVariable("XDG_DATA_HOME", before);
                }
        }
    }
}
