using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using SkiaSharp;

namespace MissionPlannerLinux
{
    // Lays the windows over one another for a frame, and the text cursor and the line of what is dragged on top.
    sealed class Composer
    {
        // A page that opens is shown once all of it is painted, or there would be holes in it. What is not painted
        // in this time is not waited for again.
        static readonly TimeSpan longest = TimeSpan.FromSeconds(2);

        readonly Stopwatch waited = new Stopwatch();
        readonly HashSet<Hwnd> without = new HashSet<Hwnd>();

        // True while the last frame stays, since a part of the next one is not there or not painted yet.
        public bool Waits => waited.IsRunning;

        // False when what it drew is not to be shown.
        public bool Draw(SKCanvas canvas)
        {
            var changes = XplatUIMine.Changes;
            var windows = XplatUIMine.WindowsInOrder();
            if (!IsWhole(windows))
                return false;

            canvas.Clear(SKColors.Black);
            foreach (var window in windows)
                try
                {
                    FormsRender.DrawOntoCanvas(window.client_window, canvas, true);
                }
                catch (Exception e)
                {
                    // a form that closes meanwhile costs its part of this frame, and not the program
                    Console.WriteLine(e);
                }

            // Neither inverts what it lies on. A V3D, the chip of a Raspberry Pi, says that it can, and draws nothing then.
            if (XplatUIMine.TextCursor(out var at, out var color))
                Fill(canvas, at, new SKColor((uint) color.ToArgb()));
            if (XplatUIMine.DraggedLine(out at))
            {
                Fill(canvas, System.Drawing.Rectangle.Inflate(at, 1, 1), SKColors.Black);
                Fill(canvas, at, SKColors.White);
            }

            // the page can have begun to change meanwhile
            if (changes != XplatUIMine.Changes && waited.Elapsed < longest)
            {
                waited.Start();
                return false;
            }

            waited.Reset();
            return true;
        }

        static void Fill(SKCanvas canvas, System.Drawing.Rectangle at, SKColor color)
        {
            using (var paint = new SKPaint { Color = color })
                canvas.DrawRect(SKRect.Create(at.X, at.Y, at.Width, at.Height), paint);
        }

        bool IsWhole(List<Hwnd> windows)
        {
            List<Hwnd> bare;
            lock (Hwnd.windows)
                bare = Hwnd.windows.Values.OfType<Hwnd>()
                    .Where(w => !w.HasClient && !without.Contains(w) && IsSeen(w, windows)).ToList();
            if ((bare.Count > 0 || XplatUIMine.Changing) && waited.Elapsed < longest)
            {
                waited.Start();
                return false;
            }

            without.RemoveWhere(w => w.zombie || w.HasClient);
            without.UnionWith(bare);
            return true;
        }

        static bool IsSeen(Hwnd window, List<Hwnd> windows)
        {
            for (; window != null && window.Visible && !window.zombie && window.Width > 0 && window.Height > 0; window = window.parent)
                if (window.parent == null)
                    return window.Mapped && windows.Contains(window);
            return false;
        }
    }
}
