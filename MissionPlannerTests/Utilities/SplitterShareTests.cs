using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Utilities;

namespace MissionPlannerTests.Utilities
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
    }
}
