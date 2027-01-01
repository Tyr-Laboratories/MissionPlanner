using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class VideoTests
    {
        static string Pipeline(string source) =>
            "videotestsrc is-live=true " + source +
            " ! video/x-raw,format=BGRA,width=320,height=240,framerate=30/1 ! appsink name=outsink sync=true";

        // One picture is white and the next is black.
        [TestMethod]
        public void APictureOutlivesItsBuffer()
        {
            var kept = new List<(Bitmap picture, Color first)>();
            var video = new GStreamer();
            video.OnNewImage += (sender, image) =>
            {
                if (image == null || kept.Count == 10)
                    return;
                var picture = MainV2.OwnPicture(image);
                kept.Add((picture, picture.GetPixel(160, 120)));
            };
            video.Start(Pipeline("pattern=blink"));
            try
            {
                // GStreamer looks through its plugins when it runs for the first time
                Assert.IsTrue(SpinWait.SpinUntil(() => kept.Count == 10, 20000), kept.Count + " pictures");
                Thread.Sleep(1000);
                Assert.IsTrue(kept.Select(k => k.first).Distinct().Count() > 1, "they are all alike");
                CollectionAssert.AreEqual(kept.Select(k => k.first).ToArray(),
                    kept.Select(k => k.picture.GetPixel(160, 120)).ToArray());
            }
            finally
            {
                video.Stop();
            }
        }

        // Ten seconds of video are 2.5 GB. They need no collection, and no memory that stays.
        [TestMethod]
        public void AVideoStartsNoCollection()
        {
            var hud = new HUD();
            using (var image = new Bitmap(1920, 1080))
            {
                MainV2.ShowVideo(hud, image);
                GC.Collect();
                var collections = GC.CollectionCount(2);
                var memory = Process.GetCurrentProcess().WorkingSet64;
                for (var i = 0; i < 300; i++)
                    MainV2.ShowVideo(hud, image);
                Assert.AreEqual(0, GC.CollectionCount(2) - collections, "collections");
                // the gimbal's window draws its target on them
                for (var i = 0; i < 100; i++)
                    using (var picture = MainV2.OwnPicture(image))
                    using (Graphics.FromImage(picture))
                    {
                    }

                var more = (Process.GetCurrentProcess().WorkingSet64 - memory) / 1000000;
                Assert.IsTrue(more < 50, more + " MB");
            }
        }

        // Whole pictures would wait for a window that is busy, 8 MB each at this size.
        [TestMethod]
        public void PicturesDoNotPileUp()
        {
            var shown = new List<Color>();
            var box = new System.Windows.Forms.PictureBox();
            var form = new System.Windows.Forms.Form();
            form.Controls.Add(box);
            using (var forms = FormsThread.Run(form))
            using (var busy = new ManualResetEventSlim())
            {
                var newest = new NewestPicture(box, picture => shown.Add(picture?.GetPixel(0, 0) ?? Color.Empty));
                WeakReference Give(int i)
                {
                    var picture = new Bitmap(1920, 1080);
                    picture.SetPixel(0, 0, Color.FromArgb(255, i, 0, 0));
                    newest.Show(picture);
                    return new WeakReference(picture.nativeSkBitmap);
                }

                box.BeginInvoke(new Action(busy.Wait));
                var pictures = Enumerable.Range(1, 50).Select(Give).ToList();
                GC.Collect();
                var alive = pictures.Count(p => p.IsAlive);
                busy.Set();
                forms.Ask(() => 0);
                Assert.AreEqual(Color.FromArgb(255, 50, 0, 0), shown.Last(), "the newest");
                newest.Show(null);
                forms.Ask(() => 0);
                Assert.AreEqual(Color.Empty, shown.Last(), "the end");
                Assert.IsTrue(alive <= 2, alive + " pictures wait");
            }
        }

        // What a class writes to the log while the action runs.
        static string[] Log(Type type, Action action)
        {
            var lines = new log4net.Appender.MemoryAppender();
            var logger = (log4net.Repository.Hierarchy.Logger) log4net.LogManager.GetLogger(type).Logger;
            logger.Repository.Configured = true;
            logger.AddAppender(lines);
            try
            {
                action();
            }
            finally
            {
                logger.RemoveAppender(lines);
            }

            return lines.GetEvents().Select(e => e.RenderedMessage).ToArray();
        }

        [TestMethod]
        public void AVideoThatCannotRunLeavesTheOthersPicture()
        {
            var ends = 0;
            var video = new GStreamer();
            video.OnNewImage += (sender, image) => ends += image == null ? 1 : 0;
            Stopwatch time = null;
            var lines = Log(typeof(GStreamer), () =>
            {
                video.Start("filesrc location=/nowhere ! appsink name=outsink");
                // it waits 0.5 s, 1 s and then 2 s
                Thread.Sleep(1800);
                time = Stopwatch.StartNew();
                video.Stop();
                time.Stop();
            });
            Assert.AreEqual(0, ends);
            Assert.IsTrue(time.ElapsedMilliseconds < 500, "Stop took " + time.Elapsed);
            Assert.AreEqual(lines.Count(l => l.Contains("started again")), lines.Count(l => l.StartsWith("GStreamer parse")),
                "a run after Stop");
        }

        [TestMethod]
        public void APipelineThatCannotBeReadIsTriedOnce()
        {
            var video = new GStreamer();
            Assert.IsTrue(video.Start("nosuchelement ! appsink name=outsink").Join(3000));
        }

        [TestMethod]
        public void AVideoThatStopsComesBack()
        {
            var pictures = 0;
            var video = new GStreamer();
            video.OnNewImage += (sender, image) =>
            {
                if (image != null)
                    Interlocked.Increment(ref pictures);
            };
            video.Start(Pipeline("num-buffers=10"));
            try
            {
                Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref pictures) > 20, 5000), pictures + " pictures");
            }
            finally
            {
                video.Stop();
            }
        }

        [TestMethod]
        public void StartsLeaveNothingBehind()
        {
            int Threads() => Directory.GetDirectories("/proc/self/task").Length;
            int Files() => Directory.GetFileSystemEntries("/proc/self/fd").Length;
            var video = new GStreamer();
            int threads = 0, files = 0;
            for (var start = 1; start <= 20; start++)
            {
                using (var came = new ManualResetEventSlim())
                {
                    void Came(object sender, Bitmap image) => came.Set();
                    video.OnNewImage += Came;
                    video.Start(Pipeline(""));
                    Assert.IsTrue(came.Wait(5000), "no picture");
                    video.Stop();
                    video.OnNewImage -= Came;
                }

                if (start == 5)
                    (threads, files) = (Threads(), Files());
            }

            Assert.IsTrue(Files() <= files + 2, files + " open files became " + Files());
            Assert.IsTrue(SpinWait.SpinUntil(() => Threads() <= threads + 2, 2000), threads + " threads became " + Threads());
        }

        sealed class CountingHud : HUD
        {
            public int WithVideo;

            protected override void OnPaint(System.Windows.Forms.PaintEventArgs e)
            {
                base.OnPaint(e);
                if (bgimage != null)
                    WithVideo++;
            }
        }

        // A video ends between the HUD's look at its picture and the drawing of it.
        [TestMethod]
        public void TheHudDrawsAWholeFrameWhenTheVideoEnds()
        {
            var lines = Log(typeof(HUD), () =>
            {
                var hud = new HUD { Size = new Size(320, 240), opengl = false };
                var form = new System.Windows.Forms.Form();
                form.Controls.Add(hud);
                using (var forms = FormsThread.Run(form))
                using (var picture = new Bitmap(4, 4))
                {
                    var end = false;
                    var video = new Thread(() =>
                    {
                        while (!Volatile.Read(ref end))
                        {
                            hud.bgimage = picture;
                            hud.bgimage = null;
                        }
                    });
                    video.Start();
                    Thread.Sleep(3000);
                    Volatile.Write(ref end, true);
                    video.Join();
                }
            });

            var wrong = lines.Where(l => l.Contains("Exception")).ToList();
            Assert.AreEqual(0, wrong.Count, wrong.FirstOrDefault());
        }

        [TestMethod]
        public void StopAndStartWhileTheHudDraws()
        {
            var hud = new CountingHud { Size = new Size(320, 240), opengl = false };
            var form = new System.Windows.Forms.Form();
            form.Controls.Add(hud);
            var video = new GStreamer();
            video.OnNewImage += (sender, image) => MainV2.ShowVideo(hud, image);
            using (var forms = FormsThread.Run(form))
            {
                for (var i = 0; i < 50; i++)
                {
                    video.Start(Pipeline("pattern=ball"));
                    Thread.Sleep(i % 5 * 40);
                }

                Assert.IsTrue(SpinWait.SpinUntil(() => hud.bgimage != null, 5000), "no picture");
                video.Stop();
                Assert.IsNull(hud.bgimage, "the last picture stays");
                Assert.IsTrue(hud.WithVideo > 20, hud.WithVideo + " paints with a picture");
            }
        }
    }
}
