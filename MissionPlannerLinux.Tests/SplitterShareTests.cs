using System;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.GCSViews;
using MissionPlanner.Utilities;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class SplitterShareTests
    {
        [TestMethod]
        public void AShareFollowsTheWidth()
        {
            Assert.AreEqual(480, SplitterShare.Distance(1920, 25, 300, 25, 4));
            Assert.AreEqual(640, SplitterShare.Distance(2560, 25, 300, 25, 4));
        }

        [TestMethod]
        public void NeitherSideGetsLessThanItsLeast()
        {
            Assert.AreEqual(300, SplitterShare.Distance(1000, 25, 300, 25, 4));
            Assert.AreEqual(971, SplitterShare.Distance(1000, 100, 300, 25, 4));
        }

        [TestMethod]
        public void AWidthWithNoRoomForBothGivesNone()
        {
            Assert.IsNull(SplitterShare.Distance(320, 25, 300, 25, 4));
            Assert.IsNull(SplitterShare.Distance(0, 25, 300, 25, 4));
        }

        [TestMethod]
        public void ItsShareIsReadBack()
        {
            Assert.AreEqual(25f, SplitterShare.Percent(1920, 480));
            Assert.AreEqual(0f, SplitterShare.Percent(0, 480));
        }

        [TestMethod]
        public void ThePagesLeftSideKeepsItsShare()
        {
            App.Start("<FlightSplitterPercent>25</FlightSplitterPercent><FlightSplitter>700</FlightSplitter>");
            var split = App.Ask(() => (SplitContainer) FlightData.instance.Controls.Find("MainH", true)[0]);
            void IsShare(double percent, string when) => Assert.AreEqual(percent, App.Ask(() => 100.0 * split.SplitterDistance / split.Width), 0.2, when);
            IsShare(25, "at the start");
            App.X("windowsize " + App.Window + " 1500 900");
            App.Wait(() => App.Ask(() => split.Width) < 1520);
            IsShare(25, "in a smaller window");

            // by hand
            var at = App.Ask(() => split.PointToScreen(new System.Drawing.Point(split.SplitterDistance + split.SplitterWidth / 2, split.Height / 2)));
            App.X($"mousemove {at.X} {at.Y} mousedown 1 mousemove {at.X + 50} {at.Y} mousemove {at.X + 225} {at.Y} mouseup 1");
            App.Settle();
            IsShare(40, "dragged");
            App.X("windowsize " + App.Window + " 1920 1080");
            App.Wait(() => App.Ask(() => split.Width) > 1800);
            IsShare(40, "in a larger window");
            App.Picture("splitter.png").Dispose();

            MainV2.instance.BeginInvoke((Action) MainV2.instance.Close);
            App.Wait(() => !App.IsAlive, 20);
            Assert.AreEqual(40, double.Parse(Settings.Instance["FlightSplitterPercent"], System.Globalization.CultureInfo.InvariantCulture), 0.2, "saved");
        }
    }
}
