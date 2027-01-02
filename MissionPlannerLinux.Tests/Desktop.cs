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

        delegate int ErrorHandler(IntPtr display, IntPtr error);

        [DllImport(Library)]
        static extern IntPtr XSetErrorHandler(ErrorHandler handler);

        static readonly ErrorHandler ignores = (display, error) => 0;

        [DllImport(Library)]
        static extern IntPtr XDefaultRootWindow(IntPtr display);

        [DllImport(Library)]
        static extern IntPtr XGetImage(IntPtr display, IntPtr window, int x, int y, int width, int height, UIntPtr planes, int format);

        [DllImport(Library)]
        static extern int XFree(IntPtr data);

        // Reads one row of the screen again and again until the end, as often as it can, and counts how many times
        // it was of one colour.
        public static (int read, int empty) Watch(int y, int width, Func<bool> end)
        {
            var display = XOpenDisplay(IntPtr.Zero);
            var root = XDefaultRootWindow(display);
            var row = new int[width];
            var (read, empty) = (0, 0);
            for (; !end(); read++)
            {
                // an XImage, whose pixels are at byte 16, with 32 bits each
                var image = XGetImage(display, root, 0, y, width, 1, new UIntPtr(0xffffff), 2);
                var pixels = Marshal.ReadIntPtr(image, 16);
                Marshal.Copy(pixels, row, 0, width);
                XFree(pixels);
                XFree(image);
                if (Array.TrueForAll(row, pixel => pixel == row[0]))
                    empty++;
            }

            XCloseDisplay(display);
            return (read, empty);
        }

        public static void AskToClose(long window)
        {
            var display = XOpenDisplay(IntPtr.Zero);
            Assert.AreNotEqual(IntPtr.Zero, display);
            // the window can have closed since. Without a handler that ends the tests
            XSetErrorHandler(ignores);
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
