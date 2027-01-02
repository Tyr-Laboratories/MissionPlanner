using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.GCSViews.ConfigurationView;

namespace MissionPlannerLinux.Tests
{
    // The link's thread puts each parameter that comes in the place of the one before, also while a page opens.
    [TestClass]
    public class ParametersChangeTests
    {
        [TestMethod]
        public void APageGoesThroughTheParametersWhileTheyChange()
        {
            MainV2.comPort.BaseStream = new MissionPlanner.Comms.TcpSerial();
            var parameters = MainV2.comPort.MAV.param;
            MAVLink.MAVLinkParam New(string name) => new MAVLink.MAVLinkParam(name, 97539, MAVLink.MAV_PARAM_TYPE.INT32);
            foreach (var name in Enumerable.Range(0, 1400).Select(i => "P_" + i).Concat(new[] { "COMPASS_DEV_ID", "COMPASS_PRIO1_ID", "COMPASS_ORIENT" }))
                parameters[name] = New(name);
            var end = false;
            var link = new Thread(() =>
            {
                while (!Volatile.Read(ref end))
                    parameters["P_7"] = New("P_7");
            });
            using (var forms = FormsThread.Run(new System.Windows.Forms.Form()))
            {
                var pages = forms.Ask(() => new IActivate[] { new ConfigHWCompass2(), new ConfigHWIDs() });
                link.Start();
                try
                {
                    for (var i = 0; i < 200; i++)
                        foreach (var page in pages)
                            forms.Ask(() =>
                            {
                                page.Activate();
                                return 0;
                            });
                }
                finally
                {
                    Volatile.Write(ref end, true);
                    link.Join();
                    parameters.Clear();
                    MainV2.comPort.BaseStream = null;
                }
            }
        }
    }
}
