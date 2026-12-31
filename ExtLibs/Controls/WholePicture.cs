using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Shows a page once all of it is drawn. Under Mono each control is a window that draws itself, so on a
    /// slow computer a page is seen as it is built. Xwayland, the X server of a Wayland desktop, keeps a
    /// window's last picture on the screen while the property _XWAYLAND_ALLOW_COMMITS is 0. Where nothing
    /// reads that property, and where Mono does not draw through X11, a page is shown as before.
    /// </summary>
    public static class WholePicture
    {
        [DllImport("libX11")]
        static extern int XQueryTree(IntPtr display, IntPtr window, out IntPtr root, out IntPtr parent,
            out IntPtr children, out uint count);

        [DllImport("libX11")]
        static extern int XFree(IntPtr data);

        [DllImport("libX11")]
        static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);

        [DllImport("libX11")]
        static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format,
            int mode, ref IntPtr data, int count);

        [DllImport("libX11")]
        static extern int XSync(IntPtr display, bool discard);

        // Mono's own connection, so that what it sends stays in order with the drawing.
        static readonly IntPtr Display =
            Type.GetType("System.Windows.Forms.XplatUIX11, System.Windows.Forms")
                ?.GetField("DisplayHandle", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as IntPtr? ??
            IntPtr.Zero;

        // A page can open another as it opens, and a click can open one while it is drawn. The first shows them all.
        static bool showing;

        /// <summary>
        /// Runs <paramref name="change"/>, which changes what is in <paramref name="control"/>, and draws it, while
        /// the screen keeps the picture from before.
        /// </summary>
        public static void Show(Control control, Action change)
        {
            var form = control.FindForm();
            if (CanHold(form))
            {
                // The click is seen at once: what it changed already, such as the button it marks, has two of the
                // screen's refreshes to get there.
                Update(form);
                XSync(Display, false);
                Thread.Sleep(40);
            }

            Hold(control, change, () =>
            {
                // The server asks for the drawing of what has just been shown, and then for what that uncovers.
                for (var i = 0; i < 2; i++)
                {
                    XSync(Display, false);
                    Application.DoEvents();
                }
            });
        }

        /// <summary>
        /// Runs <paramref name="change"/> and draws at once what it changed in <paramref name="control"/>, so that
        /// the desktop redraws the screen once and not once for each control. No event is handled meanwhile.
        /// </summary>
        public static void Draw(Control control, Action change)
        {
            Hold(control, change, () => Update(control));
        }

        static void Update(Control control)
        {
            control.Update();
            foreach (Control child in control.Controls)
                if (child.Visible)
                    Update(child);
        }

        static bool CanHold(Form form)
        {
            return !showing && Display != IntPtr.Zero && form != null && form.IsHandleCreated && !form.InvokeRequired;
        }

        static void Hold(Control control, Action change, Action draw)
        {
            var form = control.FindForm();
            if (!CanHold(form))
            {
                change();
                return;
            }

            var window = OnTheDesktop(form.Handle);
            showing = true;
            Allow(window, false);
            try
            {
                // A page can open a box that waits for the user. The window does not wait with it, since its old
                // picture has the attitude and the camera on it, and would look live.
                using (new System.Threading.Timer(_ => Allow(window, true), null, 2000, Timeout.Infinite))
                {
                    change();
                    draw();
                }
            }
            finally
            {
                showing = false;
                Allow(window, true);
            }
        }

        /// <summary>
        /// The desktop's frame round the form, or the form's own window if it has none.
        /// </summary>
        static IntPtr OnTheDesktop(IntPtr window)
        {
            while (XQueryTree(Display, window, out var root, out var parent, out var children, out _) != 0)
            {
                if (children != IntPtr.Zero)
                    XFree(children);
                if (parent == root || parent == IntPtr.Zero)
                    break;
                window = parent;
            }

            return window;
        }

        static void Allow(IntPtr window, bool allow)
        {
            const int cardinal = 6, replace = 0;
            var value = new IntPtr(allow ? 1 : 0);
            XChangeProperty(Display, window, XInternAtom(Display, "_XWAYLAND_ALLOW_COMMITS", false),
                new IntPtr(cardinal), 32, replace, ref value, 1);
            XSync(Display, false);
        }
    }
}
