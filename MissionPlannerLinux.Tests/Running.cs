using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    // The program as a process of its own, in the state that StartupHook brings it into.
    sealed class Running
    {
        // as it was built
        public static readonly string Folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../bin/Release/linux"));

        readonly string home;
        readonly StringBuilder said = new StringBuilder();
        readonly Process process;

        // It can have a clock that the test sets, by what it writes into the file of that name.
        public Running(string state, string folder = null, string connections = "[]", string clock = null,
            string settings = "", string arguments = "")
        {
            home = App.NewHome(connections, settings);
            var start = new ProcessStartInfo(Path.Combine(folder ?? Folder, "MissionPlanner"), arguments)
                { RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["XDG_DATA_HOME"] = home;
            start.Environment["STATE"] = state;
            start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(Running).Assembly.Location;
            if (clock != null)
            {
                start.Environment["LD_PRELOAD"] = Directory.GetFiles("/usr/lib", "libfaketime.so.1",
                    new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })[0];
                start.Environment["FAKETIME_TIMESTAMP_FILE"] = clock;
                // it reads the file once a second, and lets waits alone
                start.Environment["FAKETIME_CACHE_DURATION"] = start.Environment["FAKETIME_DONT_FAKE_MONOTONIC"] = "1";
            }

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

        // The addresses that a process waits on for others, by TCP and UDP.
        public static string[] Listens(int id)
        {
            var sockets = new DirectoryInfo($"/proc/{id}/fd").GetFiles().Select(file => file.LinkTarget).ToHashSet();
            return new[] { "tcp", "tcp6", "udp", "udp6" }.SelectMany(kind => File.ReadLines($"/proc/{id}/net/{kind}").Skip(1)
                    .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    // state 0A is a TCP socket that listens, and 07 a UDP socket that is joined to nobody
                    .Where(field => field[3] == (kind.StartsWith("tcp") ? "0A" : "07") && sockets.Contains($"socket:[{field[9]}]"))
                    .Select(field => kind + " " + Address(field[1])))
                .Distinct().ToArray();
        }

        // the kernel writes an address as numbers of 32 bits, each with its last byte first
        static string Address(string hex)
        {
            var parts = hex.Split(':');
            var bytes = Convert.FromHexString(parts[0]).Chunk(4).SelectMany(four => four.Reverse()).ToArray();
            return new IPEndPoint(new IPAddress(bytes), Convert.ToInt32(parts[1], 16)).ToString();
        }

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
            return Ends(10);
        }

        public string Ends(int seconds)
        {
            Assert.IsTrue(process.WaitForExit(seconds * 1000), "it goes on");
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
