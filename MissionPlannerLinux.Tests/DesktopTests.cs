using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using DotSpatial.Data;
using IronPython.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Comms;
using MissionPlanner.Log;
using MissionPlanner.Mavlink;
using MissionPlanner.Utilities;
using NetTopologySuite.Geometries;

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

        // An aircraft is asked for its data again and again. With the clock set back by an hour, that time is ahead.
        [TestMethod]
        public void StreamsAreAskedForWhenTheClockIsSetBack()
        {
            using (var port = new MAVLinkInterface { BaseStream = new CommsInjection() })
            {
                var asked = 0;
                port.OnPacketSent += (sender, message) => asked += message.msgid == (uint) MAVLink.MAVLINK_MSG_ID.REQUEST_DATA_STREAM ? 1 : 0;
                int Ask()
                {
                    asked = 0;
                    port.MAV.cs.UpdateCurrentSettings(state => { }, true, port);
                    return asked;
                }

                var all = Ask();
                Assert.AreNotEqual(0, all);
                Assert.AreEqual(0, Ask(), "it asks without a pause");
                typeof(CurrentState).GetField("lastdata", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(port.MAV.cs, DateTime.Now.AddHours(1));
                Assert.AreEqual(all, Ask());
            }
        }

        // The power can go at any moment.
        [TestMethod]
        public void SettingsAreNeverHalfWritten()
        {
            var before = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            var home = Folder();
            Directory.CreateDirectory(home + "/Mission Planner");
            var names = Enumerable.Range(0, 400).Select(i => "half_written_" + i).ToArray();
            var end = false;
            Task saves = null;
            try
            {
                Environment.SetEnvironmentVariable("XDG_DATA_HOME", home);
                foreach (var name in names)
                    Settings.Instance[name] = "a value";
                Settings.Instance.Save();
                void Save()
                {
                    while (!Volatile.Read(ref end))
                        Settings.Instance.Save();
                }

                // two threads can save at once too
                saves = Task.WhenAll(Task.Run(Save), Task.Run(Save));
                for (var i = 0; i < 300; i++)
                    Assert.IsTrue(XDocument.Load(home + "/Mission Planner/config.xml").Root.Elements()
                        .Count(setting => setting.Name.LocalName.StartsWith("half_written_")) == 400);
                Volatile.Write(ref end, true);
                saves.Wait();
                Assert.AreEqual(1, Directory.GetFiles(home + "/Mission Planner").Length, "something is left beside it");
            }
            finally
            {
                Volatile.Write(ref end, true);
                saves?.ContinueWith(task => { }).Wait();
                foreach (var name in names)
                    Settings.Instance.Remove(name);
                Environment.SetEnvironmentVariable("XDG_DATA_HOME", before);
            }
        }

        [TestMethod]
        public void APythonScriptRuns()
        {
            var engine = Python.CreateEngine();
            Assert.AreEqual(42, engine.CreateScriptSourceFromString("import os\n6*7").Execute(engine.CreateScope()));
        }

        // The file is encrypted with the address of the first network interface, and a loopback has none. Mission Planner
        // on Mono writes and reads it so, and somebody can go back to that.
        [TestMethod]
        public void SigningKeysAreWrittenAsOnMono()
        {
            var file = (string) typeof(MAVAuthKeys).GetField("keyfile", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Assert.AreEqual(NetworkInterfaceType.Loopback, NetworkInterface.GetAllNetworkInterfaces()[0].NetworkInterfaceType);
            MAVAuthKeys.AddKey("a key of today", "a word");
            MAVAuthKeys.Save();
            using (var mono = new Crypto(new byte[0]))
                StringAssert.Contains(Encoding.UTF8.GetString(mono.DecryptBuffer(File.ReadAllBytes(file))), "a key of today");
        }

        // Python writes as the console does. A program's writes UTF-8, and the test host's UTF-16.
        static MissionPlanner.Script NewScript()
        {
            var console = Console.Out;
            Console.SetOut(new StreamWriter(Stream.Null));
            var script = new MissionPlanner.Script(true);
            Console.SetOut(console);
            return script;
        }

        // Scripts for both Pythons try the old module's name first.
        [TestMethod]
        public void AModuleOfPython2IsMissing()
        {
            var file = Path.Combine(Folder(), "both.py");
            File.WriteAllText(file, "try:\n    import urllib2 as web\nexcept Exception as e:\n    print('%s: %s' % (type(e).__name__, e))\n");
            var script = NewScript();
            script.runScript(file);
            StringAssert.Contains(script.OutputWriter.RetrieveWrittenString(), "ImportError: No module named 'urllib2'");
        }

        // With Mission Planner's own functions, as from the Data page.
        [TestMethod]
        public void AnEndlessScriptCanBeStopped()
        {
            var file = Path.Combine(Folder(), "endless.py");
            File.WriteAllText(file, "Script.Sleep(1)\nprint('yaw %d' % cs.yaw)\nwhile True:\n    a = 1\n");
            var script = NewScript();
            var run = Task.Run(() => script.runScript(file));
            Assert.IsFalse(run.Wait(1000), "it ended by itself");
            script.Stop();
            Assert.IsTrue(run.Wait(3000), "it runs on");
            StringAssert.Contains(script.OutputWriter.RetrieveWrittenString(), "yaw 0");
        }

        [TestMethod]
        public void AShpFileOpens()
        {
            var file = Path.Combine(Folder(), "square.shp");
            using (var square = new FeatureSet(FeatureType.Polygon))
            {
                square.AddFeature(new Polygon(new LinearRing(new[]
                {
                    new Coordinate(0, 0), new Coordinate(0, 1), new Coordinate(1, 1), new Coordinate(1, 0),
                    new Coordinate(0, 0)
                })));
                square.SaveAs(file, true);
            }

            using (var read = FeatureSet.Open(file))
                Assert.IsTrue(read.Features.Single().Geometry.Coordinates.Distinct().Count() == 4);
        }

        [TestMethod]
        public void TheLogIndexOpens()
        {
            LogIndex index = null;
            using (var forms = FormsThread.Run(new Form()))
                Assert.IsTrue(forms.Ask(() =>
                {
                    index = new LogIndex();
                    index.Show();
                    var controls = index.Controls.Count;
                    index.Close();
                    return controls > 0;
                }));
        }

        [TestMethod]
        public void The3DButtonDoesNothing()
        {
            using (var forms = FormsThread.Run(new Form()))
                Assert.AreEqual(1, forms.Ask(() =>
                {
                    var page = new MissionPlanner.temp();
                    typeof(MissionPlanner.temp).GetMethod("but_3dmap_Click", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(page, new object[] { null, null });
                    return Application.OpenForms.Count;
                }));
        }
    }
}
