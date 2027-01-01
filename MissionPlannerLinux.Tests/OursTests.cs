using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls.BackstageView;
using MissionPlanner.GCSViews;

namespace MissionPlannerLinux.Tests
{
    // What is different on our ground station. Its aircraft and its camera come to it on this machine alone.
    [TestClass]
    public class OursTests
    {
        const string Connections = "[{\"Label\":\"aircraft\",\"Enabled\":true,\"Port\":14551,\"Protocol\":\"Udp\",\"Format\":\"MAVLink\"," +
            "\"Direction\":\"Outbound\",\"ConfigString\":\"127.0.0.1\"},{\"Label\":\"camera\",\"Enabled\":true,\"Port\":5601,\"Protocol\":\"Udp\"," +
            "\"Format\":\"Video\",\"Direction\":\"Inbound\",\"ConfigString\":\"udpsrc address=127.0.0.1 port=5601 ! fakesink\"}]";

        static readonly Stopwatch since = new Stopwatch();
        static TimeSpan started;

        [TestInitialize]
        public void Start()
        {
            since.Start();
            App.Start();
            if (started == default)
                started = since.Elapsed;
        }

        // It looks for aircraft and cameras around it by mDNS six seconds after the start, and then each half minute.
        [TestMethod]
        public void ListensOnThisMachineAlone()
        {
            var program = new Running("ground", connections: Connections,
                // as the Mission Planner before this one can have saved them
                settings: "<beta_updates>True</beta_updates><update_check>1/1/2026</update_check><joystick_name>Gamepad</joystick_name><joy_elevons>True</joy_elevons>",
                // without a joystick there, a box says so
                arguments: "/type plane /joy Gamepad");
            try
            {
                var heard = new HashSet<string>();
                var time = Stopwatch.StartNew();
                for (; time.Elapsed < TimeSpan.FromSeconds(50); Thread.Sleep(50))
                    // the one of the tests came first, and has what only one of them can have
                    heard.UnionWith(Running.Listens(program.Id).Concat(Running.Listens(Environment.ProcessId)));
                StringAssert.Contains(program.Ready(), "\nopen at the start: MainV2\n");
                CollectionAssert.AreEquivalent(new[] { "udp 127.0.0.1:5601" }, heard.ToArray(), string.Join(", ", heard));
            }
            finally
            {
                program.Kill();
            }
        }

        static bool Shows(string screen, string control) => App.Ask(() =>
        {
            MainV2.View.ShowScreen(screen);
            return MainV2.View.current.Control.Controls.Find(control, true).Any(c => c.Visible);
        });

        [TestMethod]
        public void HasNoUpdaterAndNoWebServer()
        {
            var types = typeof(MainV2).Assembly.GetTypes().Select(type => type.Name).ToArray();
            CollectionAssert.DoesNotContain(types, "Update");
            CollectionAssert.DoesNotContain(types, "httpserver");
            Assert.IsTrue(Shows("Help", "CHK_showconsole"), "the page Help is not seen");
            Assert.IsFalse(Shows("Help", "BUT_updatecheck") || Shows("Help", "BUT_betaupdate"), "Help offers an update");
            App.Settle();
            App.Picture("help.png").Dispose();
            Assert.IsFalse(Shows("FlightPlanner", "lnk_kml"), "View KML opens the web server's page");
            App.Settle();
            App.Picture("plan.png").Dispose();
            OpenPlanner();
            Assert.AreEqual((1, 0), App.Ask(() => (MainV2.instance.Controls.Find("chk_analytics", true).Length,
                MainV2.instance.Controls.Find("CHK_beta", true).Length)), "Planner has Beta Updates");
        }

        static void OpenPlanner()
        {
            App.Do(() => MainV2.View.ShowScreen("SWConfig"));
            App.Do(() =>
            {
                var pages = StartupHook.Find(MainV2.View.current.Control);
                pages.ActivatePage(pages.Pages.OfType<BackstageViewPage>().First(page => page.LinkText == "Planner"));
            });
            App.Settle();
            App.Picture("planner.png").Dispose();
        }

        [TestMethod]
        public void NoPageEnablesAJoystick()
        {
            Assert.IsFalse(typeof(MainV2).Assembly.GetTypes().Any(type => type.Name == "JoystickSetup"), "it has the page");
            App.Do(() => MainV2.View.ShowScreen("HWConfig"));
            Assert.IsFalse(App.Ask(() => StartupHook.Find(MainV2.View.current.Control).Pages.OfType<BackstageViewPage>()
                .Any(page => page.LinkText.Contains("Joystick"))), "Setup has it");
            App.Settle();
            App.Picture("setup.png").Dispose();
            OpenPlanner();
            App.Do(() =>
            {
                MainV2.View.ShowScreen("FlightData");
                FlightData.instance.tabControlactions.SelectedTab = FlightData.instance.tabActions;
            });
            App.Settle();
            App.Picture("actions.png").Dispose();
            IEnumerable<Control> All(Control control) => control.Controls.Cast<Control>().SelectMany(All).Prepend(control);
            Assert.AreEqual("", App.Ask(() => string.Join(", ", All(MainV2.instance).Concat(All(FlightData.instance))
                .Where(c => (c.Name + c.Text).Contains("joystick", StringComparison.OrdinalIgnoreCase)).Select(c => c.Name))));
        }

        // One that is not known counts as a lost packet. This is a log of a link that lost none, over the sequence's end.
        [TestMethod]
        public void KnowsEachMessageOfOurArduPilot()
        {
            var info = MAVLink.MAVLINK_MESSAGE_INFOS.GetMessageInfo(11050);
            Assert.AreEqual("GPS_STATUS_EXTENDED", info.name);
            var writer = new MAVLink.MavlinkParse();
            var log = new MemoryStream();
            for (var i = 0; i < 300; i++)
            {
                var packet = writer.GenerateMAVLinkPacket20(i % 5 == 0 ? (MAVLink.MAVLINK_MSG_ID) 11050 : MAVLink.MAVLINK_MSG_ID.HEARTBEAT,
                    i % 5 == 0 ? Activator.CreateInstance(info.type) : new MAVLink.mavlink_heartbeat_t { mavlink_version = 3 }, false, 1, 1, i % 256);
                // each after its time, in millionths of a second
                var time = BitConverter.GetBytes((DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10 + i * 10000);
                Array.Reverse(time);
                log.Write(time);
                log.Write(packet);
            }

            log.Position = 0;
            using (var port = new MAVLinkInterface { logreadmode = true, logplaybackfile = new BinaryReader(log) })
            {
                var heard = 0;
                port.OnPacketReceived += (sender, message) => heard++;
                while (log.Position < log.Length)
                    port.readPacketAsync().Wait();
                Assert.AreEqual((300, 0f), (heard, port.MAVlist[1, 1].packetslost));
            }
        }

        // The tests have a network that leads nowhere.
        [TestMethod]
        public void StartsWithNoNetwork()
        {
            Assert.IsTrue(started < TimeSpan.FromSeconds(20), started.ToString());
            while (since.Elapsed < started + TimeSpan.FromSeconds(30))
                Thread.Sleep(100);
            Assert.AreEqual("MainV2", App.Ask(() => string.Join(", ", Application.OpenForms.Cast<Form>().Select(form => form.Name))));
        }
    }
}
