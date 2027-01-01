using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using SkiaSharp;

namespace MissionPlannerLinux
{
    // Lays the forms over one another for a frame: the open ones in their order, menus and lists on top, and the
    // text cursor last.
    sealed class Composer
    {
        // A page that opens is shown once all of it is painted, or there would be holes in it. What is not painted
        // in this time is not waited for again.
        static readonly TimeSpan longest = TimeSpan.FromSeconds(2);

        readonly Stopwatch waited = new Stopwatch();
        readonly HashSet<Hwnd> without = new HashSet<Hwnd>();

        // True while the last frame stays, since a control of the next one is not painted yet.
        public bool Waits => waited.IsRunning;

        public bool Draw(SKCanvas canvas)
        {
            var windows = Windows();
            if (!Painted(windows))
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

            if (XplatUIMine.TextCursor(out var at))
                using (var paint = new SKPaint { Color = SKColors.White, BlendMode = SKBlendMode.Difference })
                    canvas.DrawRect(SKRect.Create(at.X, at.Y, at.Width, at.Height), paint);
            return true;
        }

        static List<Hwnd> Windows()
        {
            var forms = Planner.Forms();
            List<Hwnd> top;
            lock (Hwnd.windows)
                top = Hwnd.windows.Values.OfType<Hwnd>()
                    .Where(w => w.parent == null && w.Mapped && w.Visible && !w.zombie).Distinct().ToList();
            int Order(Hwnd window) =>
                window.topmost ? int.MaxValue : Array.IndexOf(forms, Control.FromHandle(window.client_window) as Form);
            return top.Select(window => (window, order: Order(window))).Where(w => w.order >= 0)
                .OrderBy(w => w.order).Select(w => w.window).ToList();
        }

        bool Painted(List<Hwnd> windows)
        {
            List<Hwnd> bare;
            lock (Hwnd.windows)
                bare = Hwnd.windows.Values.OfType<Hwnd>()
                    .Where(w => !w.HasClient && !without.Contains(w) && IsSeen(w, windows)).ToList();
            if (bare.Count > 0 && waited.Elapsed < longest)
            {
                waited.Start();
                return false;
            }

            without.RemoveWhere(w => w.zombie || w.HasClient);
            without.UnionWith(bare);
            waited.Reset();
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
