using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    // What a desktop does with a window's close button, for X11, where the tests have no desktop.
    static class Desktop
    {
        const string Library = "libX11.so.6";

        [DllImport(Library)]
        static extern IntPtr XOpenDisplay(IntPtr name);

        [DllImport(Library)]
        static extern int XCloseDisplay(IntPtr display);

        [DllImport(Library)]
        static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);

        [DllImport(Library)]
        static extern int XSendEvent(IntPtr display, IntPtr window, bool propagate, IntPtr mask, IntPtr[] e);

        public static void AskToClose(long window)
        {
            var display = XOpenDisplay(IntPtr.Zero);
            Assert.AreNotEqual(IntPtr.Zero, display);
            // an XClientMessageEvent: type, serial, send_event, display, window, message_type, format, data
            var e = new IntPtr[24];
            e[0] = (IntPtr) 33;
            e[4] = (IntPtr) window;
            e[5] = XInternAtom(display, "WM_PROTOCOLS", false);
            e[6] = (IntPtr) 32;
            e[7] = XInternAtom(display, "WM_DELETE_WINDOW", false);
            Assert.AreNotEqual(0, XSendEvent(display, (IntPtr) window, false, IntPtr.Zero, e));
            XCloseDisplay(display);
        }
    }
}
