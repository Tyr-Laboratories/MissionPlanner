using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    // The ends of the program, which is a process of its own here. All start at the same time.
    [TestClass]
    public class EndTests
    {
        static readonly string folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../bin/Release/linux"));
        static readonly Dictionary<string, Running> running = new Dictionary<string, Running>();
        static string[] before;

        sealed class Running
        {
            public readonly string Home = App.NewHome();
            readonly StringBuilder said = new StringBuilder();
            readonly Process process;

            public Running(string state)
            {
                var start = new ProcessStartInfo(Path.Combine(folder, "MissionPlanner")) 
                    { RedirectStandardOutput = true, RedirectStandardError = true };
                start.Environment["XDG_DATA_HOME"] = Home;
                start.Environment["STATE"] = state;
                start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(EndTests).Assembly.Location;
                process = Process.Start(start);
                // kept for whoever looks for the cause of a failure
                var log = TextWriter.Synchronized(new StreamWriter(Path.Combine(
                    Environment.GetEnvironmentVariable("PICTURES") ?? ".", "end-" + state + ".log")) { AutoFlush = true });
                void Hear(object sender, DataReceivedEventArgs line)
                {
                    log.WriteLine(line.Data);
                    lock (said)
                        said.AppendLine(line.Data);
                }

                process.OutputDataReceived += Hear;
                process.ErrorDataReceived += Hear;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            public string Said
            {
                get
                {
                    lock (said)
                        return said.ToString();
                }
            }

            public int Id => process.Id;

            public string Settings => File.ReadAllText(Home + "/Mission Planner/config.xml");

            // Sends the signal, and gives all that the program said.
            public string EndsBy(Action signal)
            {
                App.Wait(() => Said.Contains("\nready\n") || process.HasExited, 50, "it did not start");
                signal();
                Assert.IsTrue(process.WaitForExit(10000), "it goes on");
                process.WaitForExit();
                Assert.AreEqual(0, process.ExitCode);
                StringAssert.Contains(Settings, "<EndTests>", "the settings");
                return Said;
            }

            public void Kill()
            {
                if (!process.HasExited)
                    process.Kill();
            }
        }

        static string[] Files() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => file + " " + File.GetLastWriteTimeUtc(file).Ticks).OrderBy(file => file).ToArray();

        [ClassInitialize]
        public static void StartAll(TestContext context)
        {
            before = Files();
            foreach (var state in new[] { "window", "plain", "start", "failed", "box", "page", "pages" })
                running[state] = new Running(state);
        }

        [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
        public static void EndAll() => running.Values.ToList().ForEach(program => program.Kill());

        static string Terminated(string state) =>
            running[state].EndsBy(() => App.Run("kill", "-TERM " + running[state].Id));

        [TestMethod]
        public void ClosingEndsIt()
        {
            var program = running["window"];
            program.EndsBy(() =>
            {
                // the class is what a desktop finds its icon by
                var window = App.Run("xdotool", "search --all --pid " + program.Id + " --class \"^MissionPlanner$\"").Split('\n').First();
                Desktop.AskToClose(long.Parse(window));
            });
        }

        [TestMethod]
        public void TerminatedIsClosed()
        {
            StringAssert.Contains(Terminated("plain"), "hudshow False");
            StringAssert.Contains(running["plain"].Settings, "<CHK_hudshow>False<", "changed on the page Planner");
        }

        [TestMethod]
        public void TerminatedWhileItStarts() => StringAssert.Contains(Terminated("start"), "answer None");

        [TestMethod]
        public void TerminatedAfterAFailedStart() => Terminated("failed");

        [TestMethod]
        public void TerminatedWithAQuestionOpen() => StringAssert.Contains(Terminated("box"), "answer None");

        [TestMethod]
        public void TerminatedWhenAPageAsksAsItCloses() => StringAssert.Contains(Terminated("page"), "answer None");

        [TestMethod]
        public void WritesNothingBesideItself()
        {
            var said = Terminated("pages");
            CollectionAssert.AreEqual(before, Files(), string.Join("\n", Files().Except(before)));
            Assert.IsFalse(said.Contains("log4net:"), said);
        }
    }
}
