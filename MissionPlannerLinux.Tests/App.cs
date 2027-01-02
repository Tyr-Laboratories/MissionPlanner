using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // Mission Planner with its window, in the process of the tests. A process holds one, so a class of tests that
    // uses it has a process of its own (../MissionPlannerLinux/README.md). The mouse and the keys come from outside, by xdotool.
    static class App
    {
        static readonly Thread thread = new Thread(() => Program.Main(new string[0])) { IsBackground = true };

        public static bool IsAlive => thread.IsAlive;

        // Settings of its own, with which nothing goes to Google and no port is taken but for these connections.
        public static string NewHome(string connections = "[]", string settings = "")
        {
            var home = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;
            Directory.CreateDirectory(home + "/Mission Planner");
            File.WriteAllText(home + "/Mission Planner/config.xml",
                "<Config><analyticsoptout>True</analyticsoptout><AutoConnect>" + connections + "</AutoConnect>" + settings + "</Config>");
            return home;
        }

        public static void Start(string settings = "")
        {
            if (thread.IsAlive)
                return;
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", NewHome(settings: settings));
            // no map server is asked
            GMap.NET.GMaps.Instance.Mode = GMap.NET.AccessMode.CacheOnly;
            thread.Start();
            Wait(() => System.Windows.Forms.Hwnd.Gpu != null, 20, "there is no window");
            // no window manager is there, which would maximize it
            X("windowsize " + Window + " 1920 1080");
            Wait(() => MainV2.instance is { Visible: true } && Ask(() => MainV2.View.current?.Name) == "FlightData", 40);
            Settle();
        }

        public static T Ask<T>(Func<T> question) => (T) MainV2.instance.Invoke(question);

        public static void Do(Action action) => MainV2.instance.Invoke(action);

        public static void Wait(Func<bool> sooner, int seconds = 5, string what = "it took too long")
        {
            if (SpinWait.SpinUntil(() =>
                {
                    Thread.Sleep(20);
                    return sooner();
                }, seconds * 1000))
                return;
            // for whoever looks for the cause
            Picture("failed.png").Dispose();
            Assert.Fail(what);
        }

        // until Mission Planner's thread has done all that waits for it, and the window has shown it
        public static void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                Ask(() => 0);
                Thread.Sleep(150);
            }
        }

        public static string Run(string program, string arguments, string input = null)
        {
            var start = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = input == null, RedirectStandardInput = input != null };
            using (var process = Process.Start(start))
            {
                if (input != null)
                {
                    process.StandardInput.Write(input);
                    process.StandardInput.Close();
                }

                var said = input == null ? process.StandardOutput.ReadToEnd() : "";
                process.WaitForExit();
                Assert.AreEqual(0, process.ExitCode, program + " " + arguments);
                return said.Trim();
            }
        }

        public static void X(string arguments) => Run("xdotool", arguments);

        public static string Window => Run("xdotool", "search --name \"^Mission Planner\"").Split('\n').First();

        // The middle of a control, as the mouse finds it.
        public static string Middle(System.Windows.Forms.Control control) => Ask(() =>
        {
            var at = control.RectangleToScreen(control.ClientRectangle);
            return at.X + at.Width / 2 + " " + (at.Y + at.Height / 2);
        });

        public static SKBitmap Picture(string name)
        {
            var file = Path.Combine(Environment.GetEnvironmentVariable("PICTURES") ?? ".", name);
            Run("import", "-window root " + file);
            return SKBitmap.Decode(file);
        }

        // How much of two pictures differs, from 0 to 1.
        public static double Difference(SKBitmap a, SKBitmap b) => (double) a.Pixels.Zip(b.Pixels, (p, q) =>
            Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue) > 48).Count(d => d) / a.Pixels.Length;
    }
}
