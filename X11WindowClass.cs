using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlanner
{
    /// <summary>
    /// Gives a form's window the X11 class MissionPlanner. A Linux desktop finds a window's name and
    /// icon by its class, and Mono gives its windows none. Where Mono does not draw through X11, it
    /// does nothing.
    /// </summary>
    static class X11WindowClass
    {
        [StructLayout(LayoutKind.Sequential)]
        struct XClassHint
        {
            [MarshalAs(UnmanagedType.LPStr)] public string Name;
            [MarshalAs(UnmanagedType.LPStr)] public string Class;
        }

        [DllImport("libX11")]
        static extern int XQueryTree(IntPtr display, IntPtr window, out IntPtr root, out IntPtr parent,
            out IntPtr children, out uint count);

        [DllImport("libX11")]
        static extern int XSetClassHint(IntPtr display, IntPtr window, ref XClassHint hint);

        [DllImport("libX11")]
        static extern int XFree(IntPtr data);

        /// <summary>
        /// Handles a form's HandleCreated, so the class is there before the window shows.
        /// </summary>
        public static void Set(object form, EventArgs e)
        {
            // Mono's own connection made the window, so it is the one that knows it already.
            var display = Type.GetType("System.Windows.Forms.XplatUIX11, System.Windows.Forms")
                ?.GetField("DisplayHandle", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as IntPtr?;
            if (display == null || display == IntPtr.Zero)
                return;

            // A form's handle is its client area. The window the desktop sees is that one's parent.
            XQueryTree(display.Value, ((Form) form).Handle, out _, out var window, out var children, out _);
            if (children != IntPtr.Zero)
                XFree(children);
            var hint = new XClassHint {Name = "MissionPlanner", Class = "MissionPlanner"};
            XSetClassHint(display.Value, window, ref hint);
        }
    }
}
