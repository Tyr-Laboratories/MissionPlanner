using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;

namespace MissionPlannerLinux.Tests
{
    // A class of its own, since the pages that other tests open leave no room in the cache.
    [TestClass]
    public class ChipCacheTests
    {
        // A small computer's graphics chip has the computer's memory, and Skia gives nothing back by itself.
        [TestMethod]
        public void WhatIsNoLongerDrawnLeavesTheChip()
        {
            App.Start();

            long Used()
            {
                Hwnd.Gpu.GetResourceCacheUsage(out _, out var bytes);
                return bytes / 1000000;
            }

            // what the start has drawn goes too
            Thread.Sleep(6000);
            var before = Used();
            var box = new PictureBox { Size = new Size(800, 800) };
            App.Do(() =>
            {
                MainV2.instance.Controls.Add(box);
                box.BringToFront();
            });
            var pictures = new List<Bitmap>();
            for (var i = 0; i < 40; i++)
            {
                App.Do(() =>
                {
                    pictures.Add(new Bitmap(800, 800));
                    using (var graphics = Graphics.FromImage(pictures.Last()))
                        graphics.Clear(Color.FromArgb(i * 6, 0, 0));
                    box.Image = pictures.Last();
                    box.Refresh();
                });
                Thread.Sleep(50);
            }

            var most = Used();
            App.Do(box.Dispose);
            Assert.IsTrue(most > before + 60, before + " and " + most + " MB");
            App.Wait(() => Used() < before + 10, 10, "it stays");
        }
    }
}
