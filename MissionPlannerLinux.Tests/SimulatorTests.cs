using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.GCSViews;
using MissionPlanner.Joystick;
using MissionPlanner.Log;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // Mission Planner with ArduPilot's own simulator of a plane, which flies five times as fast as a real one.
    [TestClass]
    public class SimulatorTests
    {
        static readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;
        static Process simulator;

        static Form Dialog() => Planner.Forms().LastOrDefault(form => form.Modal);

        static MAVLink.MAVLinkParamList Parameters => MainV2.comPort.MAV.param;

        [ClassInitialize]
        public static void Connect(TestContext context) => Connect(0);

        // All classes are on one network, so each has an instance, with ports of its own. The aircraft takes each packet
        // on its first line, the USB, and looks at signatures on the others.
        public static void Connect(int instance, int line = 0)
        {
            var port = 14550 + 10 * instance;
            simulator = Process.Start(new ProcessStartInfo("qemu-x86_64", "/opt/arduplane/arduplane --model plane --speedup 5 --instance " + instance +
                " --home 47.5,8.5,500,90 --defaults /opt/arduplane/plane.parm " + (line == 0 ? "" : "--serial0 udpclient:127.0.0.1:9 ") + "--serial" + line + " udpclient:127.0.0.1:" + port)
                { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true });
            simulator.OutputDataReceived += (s, e) => { };
            simulator.ErrorDataReceived += (s, e) => { };
            simulator.BeginOutputReadLine();
            simulator.BeginErrorReadLine();

            App.Start("<UDP_port>" + port + "</UDP_port>");
            App.Do(() => MainV2._connectionControl.CMB_serialport.Text = "UDP");
            var button = App.Ask(() => MainV2.instance.MainMenu.RectangleToScreen(MainV2.instance.MenuConnect.Bounds));
            App.X("mousemove " + (button.X + button.Width / 2) + " " + (button.Y + button.Height / 2) + " click 1");
            App.Wait(() => Dialog() is { Visible: true, Text: "Listern Port" }, 10, "no question for the port");
            App.Settle();
            App.X("key Return");
            App.Wait(() => Parameters.TotalReported > 1000 && Parameters.TotalReceived == Parameters.TotalReported && Dialog() == null,
                35, "not connected");
            // In the end the title names the aircraft, and in the same turn Setup or Config opens again if it is shown.
            App.Wait(() => App.Ask(() => MainV2.instance.Text.Contains(" on ")), 10, "the connection does not end");
        }

        [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
        public static void End() => simulator.Kill();

        static void Click(Control control) => App.X("mousemove " + App.Middle(control) + " click 1");

        static Control Find(Control page, string name) => App.Ask(() => page.Controls.Find(name, true).First());

        [TestMethod]
        public void AParameterIsWritten()
        {
            var port = MainV2.comPort;
            Assert.IsTrue(port.setParam(port.MAV.sysid, port.MAV.compid, "WP_RADIUS", 77));
            port.MAV.param["WP_RADIUS"].Value = 1;
            Assert.AreEqual(77, port.GetParam(port.MAV.sysid, port.MAV.compid, "WP_RADIUS"));
        }

        // A joystick that somebody enabled, with each stick at its end.
        sealed class FullSticks : JoystickBase
        {
            public FullSticks() : base(() => MainV2.comPort) => enabled = true;
            public override bool AcquireJoystick(string name) => true;
            public override void UnAcquireJoyStick() { }
            public override bool IsJoystickValid() => true;
            public override int getNumberPOV() => 0;
            public override int getNumButtons() => 0;
            public override IMyJoystickState GetCurrentState() => null;
            public override short getValueForChannel(int channel) => 2000;
        }

        [DataTestMethod]
        [DataRow(false, MAVLink.MAVLINK_MSG_ID.RC_CHANNELS_OVERRIDE)]
        [DataRow(true, MAVLink.MAVLINK_MSG_ID.MANUAL_CONTROL)]
        public void NoStickValueIsSent(bool manual, MAVLink.MAVLINK_MSG_ID values)
        {
            var sent = new ConcurrentBag<uint>();
            void Sent(object port, MAVLink.MAVLinkMessage message) => sent.Add(message.msgid);
            var joystick = new FullSticks { manual_control = manual };
            for (var i = 1; i <= 18; i++)
                joystick.setChannel(i, joystickaxis.X, false, 0);
            MainV2.comPort.OnPacketSent += Sent;
            try
            {
                MainV2.joystick = joystick;
                App.Wait(() => sent.Contains((uint) MAVLink.MAVLINK_MSG_ID.HEARTBEAT), 10, "it is not seen what is sent");
                Thread.Sleep(1000);
            }
            finally
            {
                MainV2.joystick = null;
                MainV2.comPort.OnPacketSent -= Sent;
            }

            Assert.IsFalse(sent.Contains((uint) values), values.ToString());
        }

        // The lines from one point of the mission to the next, which are of a yellow that little else is
        static void AssertLines(string name)
        {
            using (var picture = App.Picture(name))
            {
                var yellow = picture.Pixels.Count(pixel => pixel is { Red: > 240, Green: > 200, Blue: < 40 });
                Assert.IsTrue(yellow > 1000, name + " has " + yellow + " yellow pixels");
            }
        }

        [TestMethod]
        public void AMissionIsFlownAndItsLogOpens()
        {
            var plan = FlightPlanner.instance;
            string[] Rows() => App.Ask(() => plan.Commands.Rows.Cast<DataGridViewRow>()
                .Select(row => string.Join(" ", row.Cells.Cast<DataGridViewCell>().Take(8)
                    .Select(cell => double.TryParse(cell.Value.ToString(), out var number) ? number : cell.Value))).ToArray());

            App.Do(() =>
            {
                MainV2.View.ShowScreen("FlightPlanner");
                plan.TXT_homelat.Text = "47.5";
                plan.TXT_homelng.Text = "8.5";
                plan.TXT_homealt.Text = "500";
                plan.AddCommand(MAVLink.MAV_CMD.TAKEOFF, 15, 0, 0, 0, 0, 0, 50);
                plan.AddCommand(MAVLink.MAV_CMD.WAYPOINT, 0, 0, 0, 0, 8.506, 47.5, 60);
                plan.AddCommand(MAVLink.MAV_CMD.WAYPOINT, 0, 0, 0, 0, 8.506, 47.503, 60);
                plan.AddCommand(MAVLink.MAV_CMD.WAYPOINT, 0, 0, 0, 0, 8.5, 47.503, 60);
            });
            App.Settle();
            var written = Rows();
            Assert.AreEqual(4, written.Length);
            Click(plan.BUT_write);
            App.Settle();
            App.Wait(() => Dialog() == null, 20, "writing does not end");
            App.Do(() => plan.Commands.Rows.Clear());
            Click(plan.BUT_read);
            App.Wait(() =>
            {
                // the simulator's home can lie a hand's breadth beside the one that was written
                if (Dialog() is { Text: "Reset Home Coords" } question)
                    question.BeginInvoke((Action) question.Close);
                return Rows().Length == 4 && Dialog() == null;
            }, 20, "not read back");
            Assert.AreEqual(string.Join("\n", written), string.Join("\n", Rows()));
            App.Settle();
            AssertLines("simulator-plan.png");

            var data = FlightData.instance;
            App.Do(() =>
            {
                MainV2.View.ShowScreen("FlightData");
                data.tabControlactions.SelectedTab = data.tabControlactions.TabPages["tabActions"];
                data.gMapControl1.Zoom = 16;
            });
            App.Settle();
            var state = MainV2.comPort.MAV.cs;
            App.Wait(() => state.prearmstatus, 60, "never ready to arm: " + state.messageHigh);
            // it lies beyond the edge of the narrow panel
            var arm = (MyButton) Find(data, "BUT_ARM");
            arm.BeginInvoke((Action) arm.PerformClick);
            App.Wait(() => state.armed, 10, "not armed");
            Click(Find(data, "BUT_quickauto"));
            App.Wait(() => state.mode == "Auto", 10, "not in Auto");
            App.Wait(() => state.wpno >= 4, 60, "it does not fly the mission");
            App.Wait(() => state.Location.GetDistance(new PointLatLngAlt(47.503, 8.5)) < Parameters["WP_RADIUS"].Value, 30,
                "it does not fly to the last point");
            Assert.IsTrue(state.alt > 40, state.alt + " m");
            AssertLines("simulator-data.png");

            var log = Directory.GetFiles(folder, "*.BIN", SearchOption.AllDirectories).Single();
            LogBrowse browse = null;
            App.Do(() => (browse = new LogBrowse { logfilename = log }).Show());
            try
            {
                var tree = (TreeView) Find(browse, "treeView1");
                App.Wait(() => App.Ask(() => tree.Nodes.Cast<TreeNode>().Any(node => node.Text.StartsWith("ATT"))), 30, "the log is not read");
                App.Settle();
                App.Picture("simulator-log.png").Dispose();
            }
            finally
            {
                App.Do(browse.Close);
            }

            // what Mission Planner wrote down of the flight, and the aircraft's own log
            var logs = Directory.CreateDirectory(Path.Combine(folder, "both")).FullName;
            var record = Directory.GetFiles(Settings.Instance.LogDir, "*.tlog", SearchOption.AllDirectories).Single();
            // it is still being written, so .NET does not open it
            App.Run("cp", "\"" + record + "\" " + logs + "/flight.tlog");
            App.Run("cp", log + " " + logs + "/flight.bin");
            LogIndex index = null;
            App.Do(() =>
            {
                Settings.Instance.LogDir = logs;
                (index = new LogIndex()).Show();
            });
            try
            {
                App.Settle();
                Click(Find(index, "but_defaultlogdir"));
                var table = (DataGridView) Find(index, "dataGridView1");
                App.Wait(() => App.Ask(() => table.Rows.Count) == 2, 30, "the folder is not read");
                App.Settle();
                App.Picture("simulator-logs.png").Dispose();
                foreach (var row in App.Ask(() => table.Rows.Cast<DataGridViewRow>().Select(row => (LogIndex.loginfo) row.Tag).ToArray()))
                {
                    // Mission Planner's own log counts its seconds, of which the simulator needs a fifth
                    Assert.IsTrue(row.TimeInAir > 3 && row.DistTraveled > 1000, row.Name + ": " + row.TimeInAir + " s, " + row.DistTraveled + " m");
                    Assert.IsNotNull(row.img, "no map of " + row.Name);
                }
            }
            finally
            {
                App.Do(index.Close);
            }
        }
    }
}
