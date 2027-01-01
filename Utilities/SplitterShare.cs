using System;

namespace MissionPlanner.Utilities
{
    /// <summary>
    /// Where a splitter stands, as a share of the width in percent, so that it is right on every screen.
    /// </summary>
    public static class SplitterShare
    {
        /// <summary>
        /// The left side's width, with no less than the least on either side. Null where both do not fit.
        /// </summary>
        public static int? Distance(int width, float percent, int leastLeft, int leastRight, int splitter)
        {
            int most = width - splitter - leastRight;
            if (most < leastLeft)
                return null;
            return Math.Max(leastLeft, Math.Min(most, (int) Math.Round(width * percent / 100)));
        }

        public static float Percent(int width, int distance)
        {
            return width <= 0 ? 0 : 100f * distance / width;
        }
    }
}
