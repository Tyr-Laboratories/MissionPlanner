using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    // The program alone on its screen, with the connections that our ground station gives it.
    [TestClass]
    public class GroundTests
    {
        const string Connections = "[{\"Label\":\"aircraft\",\"Enabled\":true,\"Port\":14551,\"Protocol\":\"Udp\",\"Format\":\"MAVLink\"," +
            "\"Direction\":\"Outbound\",\"ConfigString\":\"127.0.0.1\"},{\"Label\":\"camera\",\"Enabled\":true,\"Port\":5601,\"Protocol\":\"Udp\"," +
            "\"Format\":\"Video\",\"Direction\":\"Inbound\",\"ConfigString\":\"udpsrc address=127.0.0.1 port=5601 ! fakesink\"}]";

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
                    heard.UnionWith(Running.Listens(program.Id));
                StringAssert.Contains(program.Ready(), "\nopen at the start: MainV2\n");
                CollectionAssert.AreEquivalent(new[] { "udp 127.0.0.1:5601" }, heard.ToArray(), string.Join(", ", heard));
            }
            finally
            {
                program.Kill();
            }
        }
    }
}
