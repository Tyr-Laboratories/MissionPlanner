using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities;

namespace MissionPlannerLinux.Tests
{
    // The descriptions of the parameters, as ArduPilot's server has them
    [TestClass]
    public class ParameterDescriptionTests
    {
        static void Describe(string parameters)
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", App.NewHome());
            File.WriteAllText(Path.Combine(Settings.GetDataDirectory(), "ArduPlane.apm.pdef.xml"), "<paramfile><vehicles><parameters name=\"ArduPlane\"><param humanName=\"Trim\" name=\"ArduPlane:TRIM\" documentation=\"The plane's\">" +
                                    "<field name=\"Range\">1 2</field></param></parameters></vehicles><libraries>" + parameters + "</libraries></paramfile>");
            ParameterMetaDataRepositoryAPMpdef.Reset();
        }

        static string Ask(string name, string key) => ParameterMetaDataRepositoryAPMpdef.GetParameterMetaData(name, key, "ArduPlane");

        [TestMethod]
        public void EachKindOfDescriptionIsFound()
        {
            Describe(@"
<parameters name=""A_""><param humanName=""Pin"" name=""A_PIN"" documentation=""Where it is""><values><value code=""0"">Off</value><value code=""1"">On</value></values></param>
    <param humanName=""Twice"" name=""A_TWO"" documentation=""The first""></param></parameters>
<parameters name=""B_""><param humanName=""Twice"" name=""A_TWO"" documentation=""The second""><field name=""Units"">m</field></param>
    <param humanName=""Library"" name=""TRIM"" documentation=""The library's""><field name=""Units"">us</field></param></parameters>
<parameters><param name=""HIDDEN"" documentation=""In a group without a name""></param></parameters>");
            Assert.AreEqual("Where it is", Ask("A_PIN", ParameterMetaDataConstants.Description));
            Assert.AreEqual("Pin", Ask("A_PIN", ParameterMetaDataConstants.DisplayName));
            Assert.AreEqual("0:Off,1:On,", Ask("A_PIN", ParameterMetaDataConstants.Values));
            Assert.AreEqual("", Ask("A_PIN", ParameterMetaDataConstants.Units));
            // the first that has it
            Assert.AreEqual("The first", Ask("A_TWO", ParameterMetaDataConstants.Description));
            Assert.AreEqual("m", Ask("A_TWO", ParameterMetaDataConstants.Units));
            // the vehicle's own before the library's
            Assert.AreEqual("The plane's", Ask("TRIM", ParameterMetaDataConstants.Description));
            Assert.AreEqual("1 2", Ask("TRIM", ParameterMetaDataConstants.Range));
            Assert.AreEqual("us", Ask("TRIM", ParameterMetaDataConstants.Units));
            Assert.AreEqual("", Ask("HIDDEN", ParameterMetaDataConstants.Description));
            Assert.AreEqual("", Ask("NONE", ParameterMetaDataConstants.Description));
        }

        // A download that is done takes the old ones out, and that can be between two steps of a question.
        [TestMethod]
        public void ADescriptionIsThereWhileNewOnesCome()
        {
            Describe("<parameters name=\"A_\"><param name=\"A_PIN\" documentation=\"Where it is\"></param></parameters>");
            var end = false;
            var other = new Thread(() =>
            {
                while (!Volatile.Read(ref end))
                    ParameterMetaDataRepositoryAPMpdef.Reset();
            });
            other.Start();
            try
            {
                for (var i = 0; i < 3000; i++)
                    Assert.AreEqual("Where it is", Ask("A_PIN", ParameterMetaDataConstants.Description), "question " + i);
            }
            finally
            {
                Volatile.Write(ref end, true);
                other.Join();
            }
        }

        // The full list asks five times for each of 1400 parameters. ArduPilot's file has 6000, and to walk through it for
        // each question took seconds.
        [TestMethod]
        public void ALongListOfParametersIsDescribedAtOnce()
        {
            Describe("<parameters name=\"P_\">" + string.Concat(Enumerable.Range(0, 6000)
                .Select(i => $"<param humanName=\"{i}\" name=\"P_{i}\" documentation=\"Number {i}\"><field name=\"Units\">m</field></param>")) + "</parameters>");
            Assert.AreEqual("Number 0", Ask("P_0", ParameterMetaDataConstants.Description));
            var time = Stopwatch.StartNew();
            for (var i = 0; i < 1400; i++)
                foreach (var key in new[] { ParameterMetaDataConstants.Description, ParameterMetaDataConstants.Units, ParameterMetaDataConstants.Range, ParameterMetaDataConstants.Increment, ParameterMetaDataConstants.Bitmask })
                    Ask("P_" + (5999 - i), key);
            Assert.IsTrue(time.ElapsedMilliseconds < 200, time.ElapsedMilliseconds + " ms");
        }
    }
}
