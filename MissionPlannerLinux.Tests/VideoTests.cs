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
    }
}
