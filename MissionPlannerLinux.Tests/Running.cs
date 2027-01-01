using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    // The program as a process of its own, in the state that StartupHook brings it into.
    sealed class Running
    {
        // as it was built
        public static readonly string Folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../bin/Release/linux"));

        readonly string home = App.NewHome();
        readonly StringBuilder said = new StringBuilder();
        readonly Process process;

        public Running(string state, string folder = null)
        {
            var start = new ProcessStartInfo(Path.Combine(folder ?? Folder, "MissionPlanner"))
                { RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["XDG_DATA_HOME"] = home;
            start.Environment["STATE"] = state;
            start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(Running).Assembly.Location;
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

        public string Settings => File.ReadAllText(home + "/Mission Planner/config.xml");

        // Gives what the program said until it was in its state.
        public string Ready()
        {
            App.Wait(() => Said.Contains("\nready\n") || process.HasExited, 50, "it did not start");
            Assert.IsFalse(process.HasExited, "it has ended");
            return Said;
        }

        // Sends the signal, and gives all that the program said.
        public string EndsBy(Action signal)
        {
            Ready();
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
}
