using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.Controls.BackstageView;
using MissionPlanner.GCSViews;
using MissionPlanner.Utilities;

namespace MissionPlannerLinux.Tests
{
    // Does the same thing again and again, and looks at what stays. A ground station runs for days.
    static class Rounds
    {
        // ROUNDS in the environment asks for more.
        static readonly int count = int.Parse(Environment.GetEnvironmentVariable("ROUNDS") ?? "20");

        // What is measured, and by how much it can be more in the end. Some of it comes once, when it is first needed, as
        // the window of a menu does. One window, thread or file for each round is more than that. The chip and the whole
        // memory go up and down by more, and fifty rounds tell more of them than twenty.
        static readonly (string what, Func<double> now, double room)[] measures =
        {
            ("windows", () => App.Ask(() => Hwnd.windows.Count), 5),
            // but for those of .NET's pool, which end when they have nothing to do
            ("threads", () => Process.GetCurrentProcess().Threads.Count - ThreadPool.ThreadCount, 3),
            // but for .NET's libraries, each of which is loaded when it is first needed
            ("files", () => Directory.GetFiles("/proc/self/fd").Count(file => new FileInfo(file).LinkTarget?.EndsWith(".dll") == false), 5),
            ("things on the chip", () =>
            {
                Hwnd.Gpu.GetResourceCacheUsage(out var things, out _);
                return things;
            }, 5),
            (".NET's MB", () => GC.GetTotalMemory(false) / 1000 / 1000.0, 0.6),
            ("MB in all", () => Process.GetCurrentProcess().WorkingSet64 / 1000000, 100)
        };

        // The first five rounds warm up. Some of it comes and goes, as the chip's pictures do. So the most of the
        // next five stands against the least of the last five.
        public static void LeaveNothing(string name, Action round)
        {
            var seen = new List<double[]>();
            while (seen.Count < count)
            {
                round();
                App.Settle();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                seen.Add(measures.Select(measure => measure.now()).ToArray());
            }

            var all = measures.Select((measure, i) => (text: measure.what + ": " + string.Join(" ", seen.Select(now => now[i])),
                grows: seen.Skip(count - 5).Min(now => now[i]) > seen.Skip(5).Take(5).Max(now => now[i]) + measure.room)).ToArray();
            File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("PICTURES") ?? ".", "rounds-" + name + ".txt"), all.Select(line => line.text));
            Assert.AreEqual("", string.Join("\n", all.Where(line => line.grows).Select(line => line.text)));
        }
    }

    // Each kind is a class, and so has a process of its own beside the others.
    [TestClass]
    public class PageRoundsTests
    {
        static BackstageView Find(Control control) =>
            control as BackstageView ?? control.Controls.Cast<Control>().Select(Find).FirstOrDefault(found => found != null);

        public static void OpenEveryPage()
        {
            foreach (var name in new[] { "FlightPlanner", "HWConfig", "SWConfig", "Simulation", "Help", "FlightData" })
            {
                App.Do(() => MainV2.View.ShowScreen(name));
                var pages = App.Ask(() => Find(MainV2.View.current.Control));
                foreach (var page in App.Ask(() => pages?.Pages.OfType<BackstageViewPage>().ToArray()) ?? new BackstageViewPage[0])
                {
                    // some pages ask or warn first
                    var opened = MainV2.instance.BeginInvoke((Action) (() => pages.ActivatePage(page)));
                    App.Wait(() =>
                    {
                        // but for a box that ends by itself
                        var question = Planner.Forms().LastOrDefault(form => form.Modal && !(form is ProgressReporterDialogue));
                        question?.BeginInvoke((Action) question.Close);
                        return opened.IsCompleted;
                    }, 20, "a page does not open");
                }
            }
        }

        [TestMethod]
        public void EveryPageIsOpened()
        {
            SimulatorTests.Connect(1);
            try
            {
                Rounds.LeaveNothing("pages", OpenEveryPage);
            }
            finally
            {
                SimulatorTests.End();
            }
        }
    }

    [TestClass]
    public class SizeRoundsTests
    {
        [TestMethod]
        public void TheWindowGetsAnotherSize()
        {
            App.Start();
            Rounds.LeaveNothing("sizes", () =>
            {
                foreach (var size in new[] { "1400 900", "1920 1080" })
                {
                    App.X("windowsize " + App.Window + " " + size);
                    App.Settle();
                }
            });
        }
    }

    [TestClass]
    public class VideoRoundsTests
    {
        [TestMethod]
        public void TheVideoIsCutAndComesBack()
        {
            App.Start();
            var camera = new GStreamer();
            FlightData.hudGStreamer.Start("tcpclientsrc host=127.0.0.1 port=5698 ! jpegparse ! jpegdec ! videoconvert ! " +
                                          "video/x-raw,format=BGRA ! appsink name=outsink sync=false");
            try
            {
                Rounds.LeaveNothing("video", () =>
                {
                    App.Do(() => MainV2.View.ShowScreen("FlightPlanner"));
                    camera.Stop();
                    Thread.Sleep(300);
                    camera.Start("videotestsrc is-live=true ! video/x-raw,format=I420,width=1280,height=720,framerate=30/1 ! jpegenc ! " +
                                 "tcpserversink host=127.0.0.1 port=5698");
                    Thread.Sleep(300);
                    App.Do(() => MainV2.View.ShowScreen("FlightData"));
                    var pictures = FlightData.myhud.VideoPictures;
                    App.Wait(() => FlightData.myhud.VideoPictures > pictures + 5, 20, "no video");
                });
            }
            finally
            {
                FlightData.hudGStreamer.Stop();
                camera.Stop();
            }
        }
    }

    [TestClass]
    public class DialogRoundsTests
    {
        [TestMethod]
        public void DialogsAndAMenuOpenAndClose()
        {
            App.Start();
            Rounds.LeaveNothing("dialogs", () =>
            {
                var text = "";
                foreach (var open in new Action[]
                         {
                             () => new OpenFileDialog().ShowDialog(),
                             () => MessageBox.Show("A plain message.", "Message", MessageBoxButtons.YesNoCancel),
                             () => CustomMessageBox.Show("Mission Planner's own message.", "Message", CustomMessageBox.MessageBoxButtons.YesNo),
                             () => InputBox.Show("Title", "Question", ref text)
                         })
                {
                    var closed = MainV2.instance.BeginInvoke(open);
                    Form dialog = null;
                    App.Wait(() => (dialog = Planner.Forms().LastOrDefault(form => form.Modal && form.Visible)) != null);
                    Thread.Sleep(100);
                    App.Do(dialog.Close);
                    App.Wait(() => closed.IsCompleted);
                }

                var menu = FlightData.instance.gMapControl1.ContextMenuStrip;
                App.X("mousemove 900 400 click 3");
                App.Wait(() => menu.Visible, 10, "no menu");
                App.Settle();
                App.X("key Escape");
                // a key that comes late closes the next dialog
                App.Wait(() => !menu.Visible, 10, "the menu stays");
            });
        }
    }

    [TestClass]
    public class SplitterRoundsTests
    {
        [TestMethod]
        public void ASplitterIsDragged()
        {
            App.Start();
            var split = App.Ask(() => (SplitContainer) FlightData.instance.Controls.Find("MainH", true)[0]);
            Rounds.LeaveNothing("splitter", () =>
            {
                foreach (var way in new[] { 20, -20 })
                {
                    var at = App.Ask(() => split.PointToScreen(new System.Drawing.Point(split.SplitterDistance + split.SplitterWidth / 2, split.Height / 2)));
                    App.X($"mousemove {at.X} {at.Y} mousedown 1 " +
                          string.Concat(Enumerable.Range(1, 10).Select(i => $"mousemove {at.X + way * i} {at.Y} ")) + "mouseup 1");
                }
            });
        }
    }
}
