using System;
using System.Diagnostics;
using MissionPlanner.GCSViews;

namespace MissionPlannerLinux
{
    // With MP_FRAMES=1, a line each second: the frames that were shown, the pictures of the camera that were new
    // in them, and the longest time between two frames.
    sealed class Frames
    {
        readonly bool on = Environment.GetEnvironmentVariable("MP_FRAMES") == "1";
        readonly Stopwatch second = Stopwatch.StartNew(), last = Stopwatch.StartNew();
        int count, pictures;
        long longest;

        public void Shown()
        {
            if (!on)
                return;
            count++;
            longest = Math.Max(longest, last.ElapsedMilliseconds);
            last.Restart();
            if (second.ElapsedMilliseconds < 1000)
                return;
            var drawn = FlightData.myhud?.VideoPictures ?? 0;
            Console.WriteLine($"frames {count} pictures {drawn - pictures} longest {longest} ms");
            (count, pictures, longest) = (0, drawn, 0);
            second.Restart();
        }
    }
}
